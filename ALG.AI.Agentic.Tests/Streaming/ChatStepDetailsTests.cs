using System.Text.Json;
using MCPClient.API.Intent.Models;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Models;
using Microsoft.Extensions.AI;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// Spec 0002: the pure step-detail builders. AC3 (intent names), AC4 (trip details), AC5 (search),
/// AC6 (lookup results), AC10 (allow-listed property set), AC11 (caps), AC12 (never throw).
/// </summary>
public sealed class ChatStepDetailsTests
{
    public static readonly string[] TripPropertyNames =
    {
        "destinationName", "destinationCode", "originName", "originCode", "month", "departureDate",
        "returnDate", "nights", "minPrice", "maxPrice", "minRating", "maxRating", "hotelName", "themes",
        "amenities", "activities", "missing", "needsMoreDetails"
    };

    [Theory]
    [InlineData(UserIntent.General, "general")]
    [InlineData(UserIntent.Package, "package")]
    [InlineData(UserIntent.Resort, "resort")]
    [InlineData(UserIntent.RestaurantMenu, "menu")]
    [InlineData(UserIntent.PowerReview, "reviews")]
    [InlineData(UserIntent.ServiceRequest, "service")]
    [InlineData(UserIntent.Greeting, "greeting")]
    [InlineData(UserIntent.OutOfScope, "general")]
    [InlineData(UserIntent.ServiceRedirect, "service")]
    // Spec 0014 AC17.
    [InlineData(UserIntent.OriginChange, "general")]
    [InlineData((UserIntent)99, "general")]
    public void Intent_ShouldMapEveryUserIntent(UserIntent intent, string expected)
    {
        // Act
        var detail = ChatStepDetails.Intent(intent);

        // Assert
        Assert.Equal(expected, detail.Intent);
    }

    [Fact]
    public void Intent_ShouldCoverEveryDefinedUserIntent()
    {
        // Assert: a new enum value must be given a name on purpose (it would map to "general").
        Assert.Equal(10, Enum.GetValues<UserIntent>().Length);
    }

    [Fact]
    public void Trip_ShouldMapPackageState()
    {
        // Arrange
        var state = FullPackageState();

        // Act
        var json = Serialize(ChatStepDetails.Trip(UserIntent.Package, state, null));

        // Assert
        Assert.Equal(TripPropertyNames, json.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Cancún", json.GetProperty("destinationName").GetString());
        Assert.Equal("CUN", json.GetProperty("destinationCode").GetString());
        Assert.Equal("New York", json.GetProperty("originName").GetString());
        Assert.Equal("JFK", json.GetProperty("originCode").GetString());
        Assert.Equal("March", json.GetProperty("month").GetString());
        Assert.Equal("2027-03-01", json.GetProperty("departureDate").GetString());
        Assert.Equal("2027-03-08", json.GetProperty("returnDate").GetString());
        Assert.Equal("7", json.GetProperty("nights").GetString());
        Assert.Equal("1000", json.GetProperty("minPrice").GetString());
        Assert.Equal("2500", json.GetProperty("maxPrice").GetString());
        Assert.Equal("3", json.GetProperty("minRating").GetString());
        Assert.Equal("5", json.GetProperty("maxRating").GetString());
        Assert.Equal("Beaches Negril", json.GetProperty("hotelName").GetString());
        Assert.Equal("Adults only", json.GetProperty("themes").GetString());
        Assert.Equal("Spa", json.GetProperty("amenities").GetString());
        Assert.Equal("Snorkeling", json.GetProperty("activities").GetString());
    }

    [Fact]
    public void Trip_ShouldDeriveMissingAndNeedsMoreDetails()
    {
        // Arrange
        var state = FullPackageState();
        state.MissingArguments = new List<string> { "Destination", "Bogus", "destination", "NIGHTS", "travelDate" };
        state.FilledArguments = 2;

        // Act
        var detail = ChatStepDetails.Trip(UserIntent.Package, state, null);
        state.FilledArguments = 3;
        var ready = ChatStepDetails.Trip(UserIntent.Package, state, null);

        // Assert: unknown dropped, duplicates removed, order kept.
        Assert.Equal(new[] { "destination", "nights", "travelDate" }, detail.Missing);
        Assert.True(detail.NeedsMoreDetails);
        Assert.False(ready.NeedsMoreDetails);
    }

    [Fact]
    public void Trip_ShouldMapPowerReviewWithoutMissingOrNeedsMoreDetails()
    {
        // Arrange
        var state = FullPackageState();
        state.MissingArguments = new List<string> { "Destination" };
        state.FilledArguments = 0;

        // Act
        var detail = ChatStepDetails.Trip(UserIntent.PowerReview, state, null);

        // Assert
        Assert.Equal("Cancún", detail.DestinationName);
        Assert.Empty(detail.Missing);
        Assert.False(detail.NeedsMoreDetails);
    }

    [Fact]
    public void Trip_ShouldMapResortAndMenu()
    {
        // Arrange: a stale package state from an earlier turn must not leak into either.
        var stalePackage = FullPackageState();
        var resort = new ResortConversationState { HotelName = "Beaches Negril", SearchText = "pools", HotelCode = "BNG" };

        // Act
        var resortJson = Serialize(ChatStepDetails.Trip(UserIntent.Resort, stalePackage, resort));
        var menuJson = Serialize(ChatStepDetails.Trip(UserIntent.RestaurantMenu, stalePackage, resort));

        // Assert
        Assert.Equal("Beaches Negril", resortJson.GetProperty("hotelName").GetString());
        AssertAllEmptyExcept(resortJson, "hotelName");
        AssertAllEmptyExcept(menuJson);
    }

    [Theory]
    [InlineData(UserIntent.General)]
    [InlineData(UserIntent.Greeting)]
    [InlineData(UserIntent.ServiceRequest)]
    [InlineData(UserIntent.Package)]
    [InlineData(UserIntent.Resort)]
    [InlineData(UserIntent.PowerReview)]
    public void Trip_ShouldReturnEmptyDetail_ForNonExtractingIntentOrNullState(UserIntent intent)
    {
        // Act
        var json = Serialize(ChatStepDetails.Trip(intent, null, null));

        // Assert
        AssertAllEmptyExcept(json);
    }

    [Fact]
    public void Search_ShouldCarryCountAndShown()
    {
        // Act
        var json = Serialize(ChatStepDetails.Search(24, 0));

        // Assert
        Assert.Equal("{\"count\":24,\"shown\":0}", json.GetRawText());
    }

    [Theory]
    [InlineData("GetResortContent", "resort")]
    [InlineData("get_restaurant_menu", "menu")]
    [InlineData("GetHotelImages", "images")]
    [InlineData("GetPowerReviews", "reviews")]
    [InlineData("GetSuggestionPackages", "packages")]
    [InlineData("InternalDiagnostics", null)]
    [InlineData(null, null)]
    public void LookupStarted_ShouldSetOnlyTarget(string? toolName, string? target)
    {
        // Act
        var json = Serialize(ChatStepDetails.LookupStarted(toolName));

        // Assert
        Assert.Equal(new[] { "target", "name", "count", "names" }, json.EnumerateObject().Select(p => p.Name));
        Assert.Equal(target, json.GetProperty("target").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("name").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("count").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("names").ValueKind);
    }

    [Theory]
    [InlineData("{\"response\":\"ok\",\"content\":{\"basicInfo\":{\"hotelName\":\"BNG\",\"resortName\":\"Beaches Negril\"}}}", "Beaches Negril")]
    [InlineData("{\"Content\":{\"BasicInfo\":{\"HotelName\":\"Beaches Negril\",\"ResortName\":\"  \"}}}", "Beaches Negril")]
    [InlineData("{\"content\":{\"basicInfo\":{\"hotelName\":null}}}", null)]
    [InlineData("{\"content\":{\"pools\":5}}", null)]
    public void LookupCompleted_ShouldReadResortName(string json, string? expected)
    {
        // Act
        var detail = ChatStepDetails.LookupCompleted("GetResortContent", Result(new TextContent(json)));

        // Assert
        Assert.Equal("resort", detail.Target);
        Assert.Equal(expected, detail.Name);
        Assert.Null(detail.Count);
        Assert.Null(detail.Names);
    }

    [Fact]
    public void LookupCompleted_ShouldCountMenuNames_DedupedIgnoringCaseAndCapped()
    {
        // Arrange: 7 entries, one duplicate differing in case, one 200-char name, one with no name.
        var longName = new string('L', 200);
        var json = MenuJson("Coco Cafe", "Bayside", "COCO CAFE", longName, "Kimonos", null, "Neptune's", "Reggae Grill");

        // Act
        var detail = ChatStepDetails.LookupCompleted("get_restaurant_menu", Result(new TextContent(json)));

        // Assert
        Assert.Equal("menu", detail.Target);
        Assert.Equal(6, detail.Count);
        Assert.NotNull(detail.Names);
        Assert.Equal(5, detail.Names!.Count);
        Assert.Equal(new[] { "Coco Cafe", "Bayside", new string('L', 79) + "…", "Kimonos", "Neptune's" }, detail.Names);
        Assert.Null(detail.Name);
    }

    [Fact]
    public void LookupCompleted_ShouldCapNamesToFive()
    {
        // Arrange
        var json = MenuJson("A", "B", "C", "D", "E", "F", "G", "H", "I");

        // Act
        var detail = ChatStepDetails.LookupCompleted("get_restaurant_menu", Result(new TextContent(json)));

        // Assert
        Assert.Equal(9, detail.Count);
        Assert.Equal(new[] { "A", "B", "C", "D", "E" }, detail.Names);
    }

    [Fact]
    public void LookupCompleted_ShouldMatchMenuRootIgnoringCase()
    {
        // Act
        var detail = ChatStepDetails.LookupCompleted(
            "get_restaurant_menu",
            Result(new TextContent("{\"Data\":[{\"RestaurantName\":\"Coco Cafe\"}]}")));

        // Assert
        Assert.Equal(1, detail.Count);
        Assert.Equal(new[] { "Coco Cafe" }, detail.Names);
    }

    [Fact]
    public void LookupCompleted_ShouldReadImagesCount()
    {
        // Arrange
        var images = string.Join(",", Enumerable.Range(1, 12).Select(i => $"{{\"imageurl\":\"https://img/{i}.jpg\"}}"));

        // Act
        var detail = ChatStepDetails.LookupCompleted("GetHotelImages", Result(new TextContent($"{{\"HotelImages\":[{images}]}}")));
        var absent = ChatStepDetails.LookupCompleted("GetHotelImages", Result(new TextContent("{\"other\":[]}")));

        // Assert
        Assert.Equal("images", detail.Target);
        Assert.Equal(12, detail.Count);
        Assert.Null(detail.Names);
        Assert.Null(absent.Count);
    }

    [Fact]
    public void LookupCompleted_ShouldReadStringAndJsonElementResults_LikeTextContent()
    {
        // Arrange
        const string json = "{\"content\":{\"basicInfo\":{\"resortName\":\"Beaches Negril\"}}}";

        // Act
        var fromString = ChatStepDetails.LookupCompleted("GetResortContent", Result(json));
        var fromJsonString = ChatStepDetails.LookupCompleted("GetResortContent", Result(JsonSerializer.SerializeToElement(json)));
        var fromJsonObject = ChatStepDetails.LookupCompleted("GetResortContent", Result(JsonDocument.Parse(json).RootElement));

        // Assert
        Assert.Equal("Beaches Negril", fromString.Name);
        Assert.Equal("Beaches Negril", fromJsonString.Name);
        Assert.Equal("Beaches Negril", fromJsonObject.Name);
    }

    [Theory]
    [InlineData("GetPowerReviews", "reviews")]
    [InlineData("GetSuggestionPackages", "packages")]
    [InlineData("InternalDiagnostics", null)]
    public void LookupCompleted_ShouldSetOnlyTarget_ForOtherTools(string toolName, string? target)
    {
        // Act
        var detail = ChatStepDetails.LookupCompleted(toolName, Result(new TextContent(MenuJson("Coco Cafe"))));

        // Assert
        Assert.Equal(new LookupStepDetail(target, null, null, null), detail);
    }

    [Theory]
    [InlineData("GetResortContent")]
    [InlineData("get_restaurant_menu")]
    [InlineData("GetHotelImages")]
    [InlineData("Unknown")]
    [InlineData(null)]
    public void Builders_ShouldNotThrow_OnMalformedInput(string? toolName)
    {
        // Arrange
        var results = new FunctionResultContent?[]
        {
            null,
            Result(null),
            Result(new TextContent("not json")),
            Result(new TextContent("null")),
            Result(new TextContent("{\"data\":5}")),
            Result(new TextContent("{\"data\":[5,\"x\",null,{\"restaurantName\":7}]}")),
            Result(new TextContent("{\"content\":[],\"hotelImages\":\"x\"}")),
            Result(new TextContent("[1,2]")),
            Result(new TextContent(null)),
            Result("{\"truncated\":"),
            Result(JsonSerializer.SerializeToElement(42)),
            Result(new object())
        };

        // Act
        var details = results.Select(r => ChatStepDetails.LookupCompleted(toolName, r!)).ToList();
        var trips = Enum.GetValues<UserIntent>().Select(i => ChatStepDetails.Trip(i, null, null)).ToList();

        // Assert
        Assert.All(details, d =>
        {
            Assert.Null(d.Name);
            Assert.True(d.Names is null or { Count: 0 });
            Assert.True(d.Count is null or 0);
        });
        Assert.All(trips, t => Assert.Empty(t.Missing));
    }

    [Fact]
    public void TripStepDetail_ShouldHaveExactlyAllowListedProperties()
    {
        // Arrange: every public property the serializer would write.
        var properties = typeof(TripStepDetail)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name))
            .OrderBy(n => n, StringComparer.Ordinal);

        // Act
        var serialized = Serialize(ChatStepDetails.Trip(UserIntent.Package, FullPackageState(), null))
            .EnumerateObject()
            .Select(p => p.Name);

        // Assert: adding a property to the record fails this test.
        Assert.Equal(TripPropertyNames.OrderBy(n => n, StringComparer.Ordinal), properties);
        Assert.Equal(TripPropertyNames, serialized);
    }

    [Fact]
    public void StepDetails_ShouldDeriveFromChatStepDetail_AndBeSealed()
    {
        // Arrange
        var types = new[] { typeof(IntentStepDetail), typeof(TripStepDetail), typeof(SearchStepDetail), typeof(LookupStepDetail) };

        // Assert
        Assert.True(typeof(ChatStepDetail).IsAbstract);
        Assert.All(types, t =>
        {
            Assert.True(t.IsSealed);
            Assert.Equal(typeof(ChatStepDetail), t.BaseType);
            Assert.DoesNotContain(t.GetProperties(), p =>
                p.PropertyType == typeof(JsonElement) || p.PropertyType == typeof(object)
                || typeof(System.Collections.IDictionary).IsAssignableFrom(p.PropertyType)
                || p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(IDictionary<,>));
        });
    }

    [Fact]
    public void Cap_ShouldReplaceControlCharactersAndTrim()
    {
        Assert.Equal("a b", ChatStepDetails.Cap("  a\u0007b  "));
        Assert.Equal("a b", ChatStepDetails.Cap("\ta\nb\r"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\u0000\u001F")]
    public void Cap_ShouldReturnNull_WhenEmpty(string? value)
    {
        Assert.Null(ChatStepDetails.Cap(value));
    }

    [Fact]
    public void Cap_ShouldKeepEightyUnits_AndTruncateLonger()
    {
        // Arrange
        var eighty = new string('x', ChatStepDetails.MaxStringLength);
        var eightyOne = new string('y', 81);

        // Act / Assert
        Assert.Equal(eighty, ChatStepDetails.Cap(eighty));
        Assert.Equal(new string('y', 79) + "…", ChatStepDetails.Cap(eightyOne));
        Assert.Equal(80, ChatStepDetails.Cap(eightyOne)!.Length);
    }

    [Fact]
    public void Cap_ShouldNotSplitSurrogatePair_WhenUnit79IsHighSurrogate()
    {
        // Arrange: units 1-78 are 'a', units 79-80 are one emoji, then more text.
        var value = new string('a', 78) + "😀" + "tail";

        // Act
        var capped = ChatStepDetails.Cap(value)!;

        // Assert
        Assert.Equal(new string('a', 78) + "…", capped);
        Assert.DoesNotContain(capped, char.IsSurrogate);
    }

    [Fact]
    public void Constants_ShouldMatchSpec()
    {
        Assert.Equal(80, ChatStepDetails.MaxStringLength);
        Assert.Equal(5, ChatStepDetails.MaxListItems);
        Assert.Equal(
            new[] { "understand", "tripDetails", "search", "lookup", "answer" },
            new[] { ChatStepKinds.Understand, ChatStepKinds.TripDetails, ChatStepKinds.Search, ChatStepKinds.Lookup, ChatStepKinds.Answer });
        Assert.Equal("lookup-3", ChatStepKinds.LookupId(3));
    }

    public static PackageConversationState FullPackageState() => new()
    {
        Destination = "Cancún",
        DestinationCode = "CUN",
        Origin = "New York",
        OriginCode = "JFK",
        Month = "March",
        DepartureDate = "2027-03-01",
        ReturnDate = "2027-03-08",
        Nights = "7",
        MinPrice = "1000",
        MaxPrice = "2500",
        MinHotelRating = "3",
        MaxHotelRating = "5",
        HotelName = "Beaches Negril",
        HotelThemes = "Adults only",
        Amenities = "Spa",
        Activities = "Snorkeling",
        FilledArguments = 5
    };

    public static string MenuJson(params string?[] names)
    {
        var entries = names.Select(n => n is null
            ? "{\"description\":\"no name\"}"
            : $"{{\"restaurantName\":{JsonSerializer.Serialize(n)},\"description\":\"d\"}}");
        return $"{{\"data\":[{string.Join(",", entries)}]}}";
    }

    private static FunctionResultContent Result(object? result) => new("call-1", result);

    private static JsonElement Serialize(object detail) =>
        JsonSerializer.SerializeToElement(detail, detail.GetType(), RecordingChatEventSink.SerializerOptions);

    private static void AssertAllEmptyExcept(JsonElement json, params string[] except)
    {
        Assert.Equal(TripPropertyNames, json.EnumerateObject().Select(p => p.Name));

        foreach (var property in json.EnumerateObject().Where(p => !except.Contains(p.Name)))
        {
            switch (property.Name)
            {
                case "missing":
                    Assert.Equal(0, property.Value.GetArrayLength());
                    break;
                case "needsMoreDetails":
                    Assert.False(property.Value.GetBoolean());
                    break;
                default:
                    Assert.Equal(JsonValueKind.Null, property.Value.ValueKind);
                    break;
            }
        }
    }
}

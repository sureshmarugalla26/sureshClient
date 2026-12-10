using System.Text.Json;
using System.Text.Json.Nodes;
using ALG.AI.Agentic.Core.DTOs.Models.Resort.HotelImages;
using MCPClient.API.Models.Chat;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>AC6 (data events, delta rule) and AC7 (parity fold).</summary>
public sealed class ChatResponseEventPublisherTests
{
    private static readonly string[] ListEvents = { "packages", "powerPackages", "hotelImages", "restaurantMenu" };

    [Fact]
    public async Task PublishAsync_ShouldEmitOneEventPerNonEmptyDataItem_InPublisherOrder()
    {
        // Arrange
        var response = FullResponse();
        var sink = new RecordingChatEventSink();

        // Act
        await new ChatResponseEventPublisher().PublishAsync(response, sink, CancellationToken.None);

        // Assert
        Assert.Equal(
            new[] { "status", "delta", "packages", "powerPackages", "resortContent", "hotelImages", "restaurantMenu", "followups" },
            sink.NonStepEvents.Select(e => e.Name));
        Assert.Equal("answering", sink.Events[0].Step);
        Assert.Equal("Here you go.", sink.Deltas.Single());

        var packages = Event(sink, "packages");
        Assert.Equal("H1", packages.GetProperty("packages")[0].GetProperty("hotelName").GetString());
        Assert.Equal("true", packages.GetProperty("packagesFlag").GetString());
        Assert.Equal("true", Event(sink, "powerPackages").GetProperty("isPowerReviewFlag").GetString());
        Assert.Equal("Coral Reef", Event(sink, "powerPackages").GetProperty("powerPackages")[0].GetProperty("hotelName").GetString());
        Assert.Equal("true", Event(sink, "resortContent").GetProperty("isResortFlag").GetString());
        Assert.Equal(5, Event(sink, "resortContent").GetProperty("resortContent").GetProperty("pools").GetInt32());
        Assert.Equal("https://img/1.jpg", Event(sink, "hotelImages").GetProperty("hotelImages")[0].GetProperty("imageurl").GetString());
        Assert.Equal("true", Event(sink, "hotelImages").GetProperty("isImageFlag").GetString());
        Assert.Equal("Coco Cafe", Event(sink, "restaurantMenu").GetProperty("restaurantMenu")[0].GetProperty("restaurantName").GetString());
        Assert.Equal("true", Event(sink, "restaurantMenu").GetProperty("isMenuFlag").GetString());
        Assert.Equal("Anything else?", Event(sink, "followups").GetProperty("followUpQuestion").GetString());
        Assert.Equal("Spa", Event(sink, "followups").GetProperty("followupOptions")[0].GetProperty("question").GetString());
    }

    [Fact]
    public async Task PublishAsync_ShouldEmitResortContent_WhenContentIsEmptyObject()
    {
        // Arrange
        var response = Response(new ChatResponseData { Assistant = "Resort info.", ResortContent = new Dictionary<string, JsonElement>(), IsResortFlag = "true" });
        var sink = new RecordingChatEventSink();

        // Act
        await new ChatResponseEventPublisher().PublishAsync(response, sink, CancellationToken.None);

        // Assert
        var resort = Assert.Single(sink.Events, e => e.Name == "resortContent");
        Assert.Equal(JsonValueKind.Object, resort.Payload.GetProperty("resortContent").ValueKind);
        Assert.Empty(resort.Payload.GetProperty("resortContent").EnumerateObject());
    }

    [Fact]
    public async Task PublishAsync_ShouldEmitNoDataEvents_WhenListsEmptyAndResortContentNull()
    {
        // Arrange
        var response = Response(new ChatResponseData { Assistant = "Hi.", ResortContent = null });
        var sink = new RecordingChatEventSink();

        // Act
        await new ChatResponseEventPublisher().PublishAsync(response, sink, CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "status", "delta" }, sink.NonStepEvents.Select(e => e.Name));
    }

    [Fact]
    public async Task PublishAsync_ShouldNotSendFallbackDelta_WhenDeltaAlreadySent()
    {
        // Arrange
        var sink = new RecordingChatEventSink();
        await sink.DeltaAsync("streamed", CancellationToken.None);

        // Act
        await new ChatResponseEventPublisher().PublishAsync(Response(new ChatResponseData { Assistant = "final" }), sink, CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "streamed" }, sink.Deltas);
        Assert.Single(sink.Events, e => e.Step == "answering");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task PublishAsync_ShouldNotSendDelta_WhenAssistantTextIsEmpty(string? assistant)
    {
        // Arrange
        var sink = new RecordingChatEventSink();

        // Act
        await new ChatResponseEventPublisher().PublishAsync(Response(new ChatResponseData { Assistant = assistant }), sink, CancellationToken.None);

        // Assert
        Assert.Empty(sink.Events);
    }

    [Fact]
    public async Task DeltaAsync_ShouldSendAnsweringOnceBeforeFirstDelta_AndIgnoreEmptyText()
    {
        // Arrange
        var sink = new RecordingChatEventSink();

        // Act
        await sink.DeltaAsync(string.Empty, CancellationToken.None);
        await sink.DeltaAsync("a", CancellationToken.None);
        await sink.DeltaAsync(string.Empty, CancellationToken.None);
        await sink.DeltaAsync("b", CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "status", "delta", "delta" }, sink.NonStepEvents.Select(e => e.Name));
        Assert.Equal("answering", sink.Events[0].Step);
        Assert.Null(sink.Events[0].Tool);
        Assert.True(sink.HasSentDelta);
    }

    [Fact]
    public async Task NullChatEventSink_ShouldNotStream_AndKeepPerTurnState()
    {
        // Arrange
        var first = new NullChatEventSink();
        var second = new NullChatEventSink();

        // Act
        await first.DeltaAsync("text", CancellationToken.None);
        await first.CompleteAsync("done", new { }, CancellationToken.None);

        // Assert
        Assert.False(first.IsStreaming);
        Assert.True(first.HasSentDelta);
        Assert.False(second.HasSentDelta);
        Assert.False(first.IsFaulted);
    }

    [Fact]
    public async Task CreateDonePayload_ShouldIncludeSteps()
    {
        // Arrange
        var sink = new RecordingChatEventSink();
        await sink.StepStartedAsync("understand", "understand", null, CancellationToken.None);
        await sink.StepCompletedAsync("understand", ChatStepDetails.Intent(MCPClient.API.Intent.Models.UserIntent.Greeting), CancellationToken.None);
        var response = FoldResponse("greeting");

        // Act
        var withSteps = JsonSerializer.SerializeToElement(
            ChatResponseEventPublisher.CreateDonePayload(response, sink.Steps), RecordingChatEventSink.SerializerOptions);
        var withoutSteps = JsonSerializer.SerializeToElement(
            ChatResponseEventPublisher.CreateDonePayload(response), RecordingChatEventSink.SerializerOptions);

        // Assert: steps is appended after the 0001 fields, never absent, and [] when none were given.
        Assert.Equal("steps", withSteps.EnumerateObject().Last().Name);
        Assert.Equal(
            "[{\"id\":\"understand\",\"kind\":\"understand\",\"state\":\"done\",\"elapsedMs\":" + sink.Steps[0].ElapsedMs + ",\"detail\":{\"intent\":\"greeting\"}}]",
            withSteps.GetProperty("steps").GetRawText());
        Assert.Equal("[]", withoutSteps.GetProperty("steps").GetRawText());
        Assert.Equal(
            withoutSteps.EnumerateObject().Where(p => p.Name != "steps").Select(p => p.ToString()),
            withSteps.EnumerateObject().Where(p => p.Name != "steps").Select(p => p.ToString()));
    }

    public static TheoryData<string> FoldCases => new() { "package", "resortEmpty", "greeting", "empty" };

    [Theory]
    [MemberData(nameof(FoldCases))]
    public async Task PublishAsync_ShouldFoldWithDoneToSerializedData(string caseName)
    {
        // Arrange
        var response = FoldResponse(caseName);
        var sink = new RecordingChatEventSink();

        // Act
        await new ChatResponseEventPublisher().PublishAsync(response, sink, CancellationToken.None);
        await sink.CompleteAsync("done", ChatResponseEventPublisher.CreateDonePayload(response), CancellationToken.None);

        // Assert
        var expected = JsonSerializer.SerializeToNode(response.Data, RecordingChatEventSink.SerializerOptions)!;
        var folded = Fold(sink.Events);
        Assert.Equal(Canonical(expected), Canonical(folded));

        var done = sink.Events[^1];
        Assert.Equal("done", done.Name);
        Assert.True(done.Terminal);
        Assert.Equal(200, done.Payload.GetProperty("status").GetInt32());
        Assert.Equal(JsonValueKind.Null, done.Payload.GetProperty("errorMessage").ValueKind);
        Assert.Single(sink.Events, e => e.Terminal);

        AssertFlagsMatchDone(sink.Events, done.Payload);
    }

    [Fact]
    public async Task Followups_WithoutComponent_ShouldKeepTodaysKeys()
    {
        // Arrange: spec 0005 AC11 — a follow-up with no component.
        var response = FoldResponse("package");
        var sink = new RecordingChatEventSink();

        // Act
        await new ChatResponseEventPublisher().PublishAsync(response, sink, CancellationToken.None);

        // Assert: exactly today's keys; no "followUpComponent", not even null.
        Assert.Equal(
            new[] { "followUpQuestion", "followupOptions" },
            Event(sink, "followups").EnumerateObject().Select(p => p.Name));
        Assert.False(JsonSerializer.SerializeToNode(response.Data, RecordingChatEventSink.SerializerOptions)!
            .AsObject().ContainsKey("followUpComponent"));
    }

    [Fact]
    public async Task Fold_WithComponent_ShouldEqualChatOldData()
    {
        // Arrange: spec 0005 AC11 — a follow-up with a TD component.
        var response = FoldResponse("package");
        response.Data.FollowUpComponent = new FollowUpComponent
        {
            SuggestionCd = FollowUpComponentCodes.TravelDates,
            ComponentType = FollowUpComponentCodes.TravelDate,
            NumberOfSelection = 0
        };
        var sink = new RecordingChatEventSink();

        // Act
        await new ChatResponseEventPublisher().PublishAsync(response, sink, CancellationToken.None);
        await sink.CompleteAsync("done", ChatResponseEventPublisher.CreateDonePayload(response), CancellationToken.None);

        // Assert
        var followups = Event(sink, "followups");
        Assert.Equal(
            new[] { "followUpQuestion", "followupOptions", "followUpComponent" },
            followups.EnumerateObject().Select(p => p.Name));
        Assert.Equal(
            "{\"suggestionCd\":\"TD\",\"componentType\":\"TravelDate\",\"numberOfSelection\":0}",
            followups.GetProperty("followUpComponent").GetRawText());

        var expected = JsonSerializer.SerializeToNode(response.Data, RecordingChatEventSink.SerializerOptions)!;
        Assert.True(expected.AsObject().ContainsKey("followUpComponent"));
        Assert.Equal(Canonical(expected), Canonical(Fold(sink.Events)));
    }

    [Fact]
    public async Task Fold_WithSelectedOrg_ShouldEqualChatOldData()
    {
        // Arrange: spec 0014 - the session origin rides on done.
        var response = FoldResponse("package");
        response.Data.SelectedOrg = "MLI";
        var sink = new RecordingChatEventSink();

        // Act
        await new ChatResponseEventPublisher().PublishAsync(response, sink, CancellationToken.None);
        await sink.CompleteAsync("done", ChatResponseEventPublisher.CreateDonePayload(response), CancellationToken.None);

        // Assert
        Assert.Equal("MLI", Event(sink, "done").GetProperty("selectedOrg").GetString());
        var expected = JsonSerializer.SerializeToNode(response.Data, RecordingChatEventSink.SerializerOptions)!;
        Assert.True(expected.AsObject().ContainsKey("selectedOrg"));
        Assert.Equal(Canonical(expected), Canonical(Fold(sink.Events)));
    }

    [Fact]
    public void CreateDonePayload_ShouldOmitSelectedOrg_WhenNull()
    {
        // Act
        var done = JsonSerializer.SerializeToElement(
            ChatResponseEventPublisher.CreateDonePayload(FoldResponse("package")),
            RecordingChatEventSink.SerializerOptions);

        // Assert: spec 0014 AC14 - never "selectedOrg": null.
        Assert.False(done.TryGetProperty("selectedOrg", out _));
    }

    /// <summary>The fold rule of §4.1, applied by a client.</summary>
    private static JsonObject Fold(IReadOnlyList<RecordedEvent> events)
    {
        var done = events.Single(e => e.Name == "done").Payload;
        var data = new JsonObject
        {
            ["user"] = Node(done, "user"),
            ["assistant"] = Node(done, "assistant"),
            ["followUpQuestion"] = "",
            ["followupOptions"] = new JsonArray(),
            ["disclaimer"] = Node(done, "disclaimer"),
            ["packages"] = new JsonArray(),
            ["powerPackages"] = new JsonArray(),
            ["packagesFlag"] = Node(done, "packagesFlag"),
            ["isResortFlag"] = Node(done, "isResortFlag"),
            ["isMenuFlag"] = Node(done, "isMenuFlag"),
            ["isPowerReviewFlag"] = Node(done, "isPowerReviewFlag"),
            ["isImageFlag"] = Node(done, "isImageFlag"),
            ["resortImagesFlag"] = Node(done, "resortImagesFlag"),
            ["hotelImages"] = new JsonArray(),
            ["restaurantMenu"] = new JsonArray(),
            ["resortContent"] = null
        };

        // Spec 0014: copied when present, omitted otherwise.
        if (done.TryGetProperty("selectedOrg", out _))
        {
            data["selectedOrg"] = Node(done, "selectedOrg");
        }

        foreach (var e in events)
        {
            switch (e.Name)
            {
                case "followups":
                    data["followUpQuestion"] = Node(e.Payload, "followUpQuestion");
                    data["followupOptions"] = Node(e.Payload, "followupOptions");

                    // Spec 0005: copied when present, omitted otherwise.
                    if (e.Payload.TryGetProperty("followUpComponent", out _))
                    {
                        data["followUpComponent"] = Node(e.Payload, "followUpComponent");
                    }

                    break;
                case "resortContent":
                    data["resortContent"] = Node(e.Payload, "resortContent");
                    break;
                case var name when ListEvents.Contains(name):
                    data[name] = Node(e.Payload, name);
                    break;
            }
        }

        return data;
    }

    private static void AssertFlagsMatchDone(IEnumerable<RecordedEvent> events, JsonElement done)
    {
        var flagByEvent = new Dictionary<string, string>
        {
            ["packages"] = "packagesFlag",
            ["powerPackages"] = "isPowerReviewFlag",
            ["resortContent"] = "isResortFlag",
            ["hotelImages"] = "isImageFlag",
            ["restaurantMenu"] = "isMenuFlag"
        };

        foreach (var e in events.Where(e => flagByEvent.ContainsKey(e.Name)))
        {
            var flag = flagByEvent[e.Name];
            Assert.Equal(done.GetProperty(flag).GetRawText(), e.Payload.GetProperty(flag).GetRawText());
        }
    }

    private static JsonNode? Node(JsonElement element, string property) =>
        JsonNode.Parse(element.GetProperty(property).GetRawText());

    private static string Canonical(JsonNode? node) => Sort(node)?.ToJsonString() ?? "null";

    private static JsonNode? Sort(JsonNode? node) => node switch
    {
        JsonObject obj => new JsonObject(obj.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => KeyValuePair.Create(p.Key, Sort(p.Value)))),
        JsonArray array => new JsonArray(array.Select(Sort).ToArray()),
        null => null,
        _ => JsonNode.Parse(node.ToJsonString())
    };

    private static JsonElement Event(RecordingChatEventSink sink, string name) =>
        sink.Events.Single(e => e.Name == name).Payload;

    private static ChatResponse Response(ChatResponseData data) => new() { Status = 200, ErrorMessage = null, Data = data };

    private static ChatResponse FullResponse() => Response(new ChatResponseData
    {
        User = "Show me everything",
        Assistant = "Here you go.",
        Disclaimer = "Subject to change",
        FollowUpQuestion = "Anything else?",
        FollowupOptions = new List<FollowupOptions> { new() { Question = "Spa" } },
        Packages = new List<Package> { new() { HotelName = "H1", HotelCode = "1", PackagePrice = "636" } },
        PowerPackages = new List<PowerReviewPackage> { new() { HotelName = "Coral Reef" } },
        PackagesFlag = "true",
        IsResortFlag = "true",
        IsMenuFlag = "true",
        IsPowerReviewFlag = "true",
        IsImageFlag = "true",
        HotelImages = new List<HotelImage> { new() { imageurl = "https://img/1.jpg", category = "Pool" } },
        RestaurantMenu = new List<RestaurantMenu> { new() { RestaurantName = "Coco Cafe" } },
        ResortContent = new Dictionary<string, JsonElement> { ["pools"] = JsonSerializer.SerializeToElement(5) }
    });

    private static ChatResponse FoldResponse(string caseName) => caseName switch
    {
        "package" => Response(new ChatResponseData
        {
            User = "Cancun in May",
            Assistant = "Here are the available packages.",
            Disclaimer = string.Empty,
            FollowUpQuestion = "Want adults-only?",
            FollowupOptions = new List<FollowupOptions> { new() { Question = "Yes" }, new() { Question = "No" } },
            Packages = new List<Package> { new() { uid = "u1", HotelName = "Grand Oasis", TemperatureMinimumValue = 21.5m } },
            PackagesFlag = "true",
            IsResortFlag = "false",
            IsMenuFlag = "false",
            IsPowerReviewFlag = "false",
            IsImageFlag = "false"
        }),
        "resortEmpty" => Response(new ChatResponseData
        {
            User = "Tell me about hotel 1",
            Assistant = "Here is what I found.",
            Disclaimer = "d",
            ResortContent = new Dictionary<string, JsonElement>(),
            PackagesFlag = "false",
            IsResortFlag = "true",
            IsMenuFlag = "false",
            IsPowerReviewFlag = "false",
            IsImageFlag = "false"
        }),
        "greeting" => Response(new ChatResponseData
        {
            User = "hi",
            Assistant = "Welcome! Great to have you here.",
            Disclaimer = string.Empty,
            FollowUpQuestion = "Tell me a little about the kind of beach vacation you're in the mood for.",
            FollowupOptions = new List<FollowupOptions> { new() { Question = "Relaxing" } },
            PackagesFlag = "false",
            IsResortFlag = "false",
            IsMenuFlag = "false",
            IsPowerReviewFlag = "false",
            IsImageFlag = "false"
        }),
        _ => Response(new ChatResponseData())
    };
}

using System.Text.Json;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Models.Chat;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Results come with facets read from those results, each with its count, and only those that split
/// the set; picking one adds that filter and searches again.
/// </summary>
public sealed class PackageRefinementsTests
{
    private static Package Pkg(string themes, string rating, string price, string amenities = "") => new()
    {
        HotelCode = "H",
        DestinationName = "Punta Cana",
        HotelThemes = themes,
        HotelRating = rating,
        PackagePrice = price,
        HotelAmenities = amenities
    };

    // 6 resorts: all All-Inclusive and On the Beach; 2 Adults Only; 3 Golf; 3 five-star.
    private static List<Package> Found() =>
    [
        Pkg("All-Inclusive, On the Beach, Adults Only", "5", "1005", "Spa, Pool"),
        Pkg("All-Inclusive, On the Beach, Adults Only, Golf", "5", "1008", "Spa, Pool"),
        Pkg("All-Inclusive, On the Beach, Golf", "4.5", "1015", "Pool"),
        Pkg("All-Inclusive, On the Beach, Golf", "5", "1100", "Pool"),
        Pkg("All-Inclusive, On the Beach", "4", "1250", "Pool"),
        Pkg("All-Inclusive, On the Beach", "3.5", "1400", "Pool")
    ];

    private static PackageConversationState Searched() => new()
    {
        Destination = "Punta Cana",
        DepartureDate = "2026-12-01",
        ReturnDate = "2026-12-08",
        Nights = "7"
    };

    // ---------------------------------------------------------------- the reply

    [Fact]
    public void Build_ShouldSummariseTheResults()
    {
        var (answer, question, _) = PackageRefinements.Build(Found(), Searched());

        Assert.Equal("Great news! I found 6 packages in Punta Cana for Dec 1 to Dec 8, 2026 (7 nights), starting from just $1,005 per person.", answer);
        Assert.Equal(PackageRefinements.Question, question);
    }

    [Fact]
    public void Options_ShouldOnlyOfferFacetsThatSplitTheResults()
    {
        var options = PackageRefinements.Options(Found(), Searched());

        // Even splits first: Golf 3/6, 5 stars and up 3/6, Under $1,100 3/6, then Adults Only and Spa 2/6.
        // No counts on the chips: the search returns a capped page, so a count would not hold.
        Assert.Equal(["Golf", "5 stars and up", "Under $1,100", "Adults Only"], options);

        // Every result is All-Inclusive and On the Beach, and has a pool: nothing to narrow.
        Assert.DoesNotContain(options, o => o.StartsWith("All-Inclusive", StringComparison.Ordinal));
        Assert.DoesNotContain(options, o => o.StartsWith("On the Beach", StringComparison.Ordinal));
        Assert.DoesNotContain(options, o => o.StartsWith("With Pool", StringComparison.Ordinal));
        Assert.True(options.Count <= PackageRefinements.MaxOptions);
    }

    [Fact]
    public void Options_ShouldSkipFiltersAlreadyApplied()
    {
        var state = Searched();
        state.HotelThemes = "Golf";
        state.MaxPrice = "1300";

        var options = PackageRefinements.Options(Found(), state);

        Assert.DoesNotContain(options, o => o.StartsWith("Golf", StringComparison.Ordinal));
        Assert.DoesNotContain(options, o => o.StartsWith("Under", StringComparison.Ordinal));
    }

    [Fact]
    public void Options_ShouldOfferOnlyKnownAmenities()
    {
        // From the live Punta Cana results: "24-hour front desk" split them, but helps nobody choose.
        var found = new List<Package>
        {
            Pkg("All-Inclusive", "5", "1000", "24-hour front desk, Spa"),
            Pkg("All-Inclusive", "5", "1000", "24-hour front desk, Spa"),
            Pkg("All-Inclusive", "5", "1000", "Pool"),
            Pkg("All-Inclusive", "5", "1000", "Pool")
        };

        var options = PackageRefinements.Options(found, Searched());

        Assert.Contains("With Spa", options);
        Assert.DoesNotContain(options, o => o.Contains("front desk", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Options_ShouldBeEmpty_WhenNothingSplits()
    {
        var same = Enumerable.Range(0, 4).Select(_ => Pkg("All-Inclusive", "5", "1000")).ToList();

        Assert.Empty(PackageRefinements.Options(same, Searched()));
        Assert.Empty(PackageRefinements.Options([Pkg("Golf", "5", "1000")], Searched())); // one result: nothing to narrow
        Assert.Equal(string.Empty, PackageRefinements.Build(same, Searched()).Question);
    }

    [Fact]
    public void Options_ShouldIgnoreValuesItCannotRead()
    {
        var odd = new List<Package>
        {
            Pkg("Adults Only", "five", "n/a"),
            Pkg("Jamaica - Montego Bay Resort Collection", "", ""),   // a spaced dash would split the chip in the UI
            Pkg("", "", "")
        };

        var options = PackageRefinements.Options(odd, Searched());

        Assert.Equal(["Adults Only"], options);
    }

    // ---------------------------------------------------------------- options that fit the trip

    // 6 family resorts; some also carry couples' themes and amenities.
    private static List<Package> FamilyFound() =>
    [
        Pkg("All-Inclusive, Family, Romance", "5", "1005", "Spa, Children's Programs"),
        Pkg("All-Inclusive, Family, Adults Only, Spa", "5", "1010", "Spa, Massage Services"),
        Pkg("All-Inclusive, Family, Golf", "4", "1200", "Pool, Children's Programs"),
        Pkg("All-Inclusive, Family, Nightlife", "4", "1300", "Pool, Babysitting"),
        Pkg("All-Inclusive, Family", "3", "1400", "Pool"),
        Pkg("All-Inclusive, Family", "3", "1500", "Pool, Children's Play Area")
    ];

    private static readonly string[] NotForFamilies =
        ["Romance", "Adults Only", "Spa", "Nightlife", "Wedding", "Gaming", "With Spa", "With Massage Services", "With Cocktail Lounge"];

    [Fact]
    public void Options_ShouldOfferNoCouplesOptions_AndKidsFirst_AfterAFamilySearch()
    {
        var state = Searched();
        state.HotelThemes = "Family";

        var options = PackageRefinements.Options(FamilyFound(), state);

        Assert.DoesNotContain(options, NotForFamilies.Contains);
        Assert.Equal("With Children's Programs", options[0]);
    }

    [Fact]
    public void Options_ShouldOfferNoCouplesOptions_WhenTheTravellersAreAFamily()
    {
        var state = Searched();
        state.Party = Party.Family;

        var options = PackageRefinements.Options(FamilyFound(), state);

        Assert.DoesNotContain(options, NotForFamilies.Contains);
        Assert.Equal("With Children's Programs", options[0]);
    }

    [Theory]
    [InlineData("Romance", null)]
    [InlineData("Adults Only", null)]
    [InlineData(null, Party.Couple)]
    public void Options_ShouldOfferNoKidsOptions_AfterACouplesSearch(string? theme, Party? party)
    {
        var state = Searched();
        state.HotelThemes = theme;
        state.Party = party;

        var options = PackageRefinements.Options(FamilyFound(), state);

        Assert.DoesNotContain(options, o => o is "Family" or "With Children's Programs" or "With Babysitting" or "With Children's Play Area" or "With Game Room");
        Assert.NotEmpty(options);
    }

    // ---------------------------------------------------------------- narrowing what the search returned

    [Theory]
    // themes, amenities, min rating, max price | expected count
    [InlineData("Golf", null, null, null, 3)]
    [InlineData("Adults Only, Golf", null, null, null, 1)]
    [InlineData(null, "Spa", null, null, 2)]
    [InlineData(null, null, "5", null, 3)]
    [InlineData(null, null, null, "1100", 3)]          // under, not at: $1,100 itself is out
    [InlineData("Golf", null, "5", "1100", 1)]
    [InlineData("beachfront", null, null, null, 6)]    // free text: the search's to read, not narrowed here
    [InlineData("Wedding", null, null, null, 6)]       // would leave nothing: the search's results stand
    [InlineData(null, null, null, null, 6)]
    public void Narrow_ShouldKeepTheFacetsPromise(string? themes, string? amenities, string? minRating, string? maxPrice, int expected)
    {
        var state = new PackageConversationState { HotelThemes = themes, Amenities = amenities, MinHotelRating = minRating, MaxPrice = maxPrice };

        Assert.Equal(expected, PackageRefinements.Narrow(Found(), state).Count);
    }

    // ---------------------------------------------------------------- reading a pick back

    [Theory]
    [InlineData("Golf", PackageRefinements.Kind.Theme, "Golf")]
    [InlineData("Golf (3)", PackageRefinements.Kind.Theme, "Golf")]            // older chip text with a count
    [InlineData("adults only", PackageRefinements.Kind.Theme, "Adults Only")]  // the list's own spelling
    [InlineData("With Spa", PackageRefinements.Kind.Amenity, "Spa")]
    [InlineData("5 stars and up", PackageRefinements.Kind.MinRating, "5")]
    [InlineData("Under $1,100", PackageRefinements.Kind.MaxPrice, "1100")]
    [InlineData("Adults Only (2)", PackageRefinements.Kind.Theme, "Adults Only")]
    [InlineData("With Spa (2)", PackageRefinements.Kind.Amenity, "Spa")]
    [InlineData("5 stars and up (3)", PackageRefinements.Kind.MinRating, "5")]
    [InlineData("Under $1,100 (3)", PackageRefinements.Kind.MaxPrice, "1100")]
    public void Recognise_ShouldReadThePickBack(string option, PackageRefinements.Kind kind, string value)
    {
        var refinement = PackageRefinements.Recognise(option)!;

        Assert.Equal(kind, refinement.Kind);
        Assert.Equal(value, refinement.Value);
    }

    [Theory]
    [InlineData("Cancun")]                 // a destination chip is not a theme
    [InlineData("With 24-hour front desk")] // not a known amenity
    [InlineData("beachfront")]             // free text, not a known theme
    [InlineData("")]
    [InlineData(null)]
    public void Recognise_ShouldIgnoreAnythingElse(string? reply)
    {
        Assert.Null(PackageRefinements.Recognise(reply));
    }

    [Fact]
    public void Apply_ShouldAddToTheFilters_NotReplaceThem()
    {
        var state = new PackageConversationState { HotelThemes = "Adults Only", PackageParameters = new() { HotelThemes = "Adults Only" } };

        PackageRefinements.Apply(new(PackageRefinements.Kind.Theme, "Golf"), state);
        PackageRefinements.Apply(new(PackageRefinements.Kind.Theme, "golf"), state); // already there
        PackageRefinements.Apply(new(PackageRefinements.Kind.MaxPrice, "1100"), state);
        PackageRefinements.Apply(new(PackageRefinements.Kind.MinRating, "5"), state);
        PackageRefinements.Apply(new(PackageRefinements.Kind.Amenity, "Spa"), state);

        Assert.Equal("Adults Only, Golf", state.HotelThemes);
        Assert.Equal("Adults Only, Golf", state.PackageParameters.HotelThemes);
        Assert.Equal("1100", state.MaxPrice);
        Assert.Equal("1100", state.PackageParameters.MaximumPrice);
        Assert.Equal("5", state.MinHotelRating);
        Assert.Equal("Spa", state.Amenities);
    }

    // ---------------------------------------------------------------- spec 0007 AC28: fellBack

    [Fact]
    public void Narrow_ShouldReportFellBack_WhenFiltersApplyAndNoneMatch()
    {
        // Arrange
        var state = new PackageConversationState { HotelThemes = "Romance" };
        var found = Found();

        // Act
        var shown = PackageRefinements.Narrow(found, state, out var fellBack);

        // Assert
        Assert.True(fellBack);
        Assert.Same(found, shown);
    }

    [Fact]
    public void Narrow_ShouldNotReportFellBack_WhenSomeMatch()
    {
        // Arrange
        var state = new PackageConversationState { HotelThemes = "Adults Only" };

        // Act
        var shown = PackageRefinements.Narrow(Found(), state, out var fellBack);

        // Assert
        Assert.False(fellBack);
        Assert.Equal(2, shown.Count);
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("beachfront", null, null)] // free text: not a filter the client applies
    [InlineData(null, null, "")]
    public void Narrow_ShouldNotReportFellBack_WhenThereAreNoFiltersToApply(string? themes, string? amenities, string? rating)
    {
        // Arrange
        var state = new PackageConversationState { HotelThemes = themes, Amenities = amenities, MinHotelRating = rating };
        var found = Found();

        // Act
        var shown = PackageRefinements.Narrow(found, state, out var fellBack);

        // Assert
        Assert.False(fellBack);
        Assert.Equal(found, shown);
    }

    [Fact]
    public void Narrow_ShouldNotReportFellBack_ForNoStateOrNoPackages()
    {
        Assert.Empty(PackageRefinements.Narrow([], new PackageConversationState { HotelThemes = "Romance" }, out var emptyFell));
        Assert.False(emptyFell);

        PackageRefinements.Narrow(Found(), null, out var nullFell);
        Assert.False(nullFell);
    }

    [Fact]
    public void Narrow_ShouldReportFellBack_WhenAPriceCapMatchesNothing()
    {
        // Arrange
        var state = new PackageConversationState { MaxPrice = "500" };

        // Act
        PackageRefinements.Narrow(Found(), state, out var fellBack);

        // Assert
        Assert.True(fellBack);
    }

    // ---------------------------------------------------------------- end to end

    [Fact]
    public async Task Results_ShouldOfferFacets_ThenSearchWithThePickedOne()
    {
        // Arrange
        var found = JsonSerializer.Serialize(Found().Select(p => new
        {
            hotelCode = p.HotelCode, destinationName = p.DestinationName, hotelThemes = p.HotelThemes,
            hotelRating = p.HotelRating, packagePrice = p.PackagePrice, hotelAmenities = p.HotelAmenities
        }));
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.PackagesResult = found;
        var turn = 0;
        var harness = new OrchestratorHarness(
            UserIntent.Package,
            toolSource: tools,
            intentService: new GatedIntentService(() => turn == 1 ? UserIntent.Package : UserIntent.General),
            packageExtractService: new CountingPackageExtractService(() => turn == 1
                ? new PackageExtractionResult { DestinationName = "Punta Cana", DestinationCode = "PUJ", DepartureDate = "2026-12-01", ReturnDate = "2026-12-08" }
                : new PackageExtractionResult()));
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        // Act
        turn = 1;
        var results = await Chat(controller, "7 nights in Punta Cana Dec 1");
        turn = 2;
        var narrowed = await Chat(controller, "Adults Only");

        // Assert: the summary and the facets…
        Assert.StartsWith("Great news! I found 6 packages in Punta Cana for Dec 1 to Dec 8, 2026 (7 nights), starting from just $1,005 per person.", results.GetProperty("assistant").GetString());
        Assert.Equal(PackageRefinements.Question, results.GetProperty("followUpQuestion").GetString());
        Assert.Contains("Adults Only", results.GetProperty("followupOptions").EnumerateArray().Select(o => o.GetProperty("question").GetString()));
        Assert.Equal(6, results.GetProperty("packages").GetArrayLength());

        // …and the pick searches again with that filter added, showing the 2 the chip promised even
        // though the search returns all 6.
        Assert.Equal(2, tools.ToolInvocations);
        Assert.Contains("\"HotelThemes\":\"Adults Only\"", tools.PackageSearches[1]);
        Assert.Contains("\"DepartureDate\":\"2026-12-01\"", tools.PackageSearches[1]);
        Assert.Equal(2, narrowed.GetProperty("packages").GetArrayLength());
        Assert.StartsWith("Great news! I found 2 packages", narrowed.GetProperty("assistant").GetString());
    }

    private static async Task<JsonElement> Chat(MCPClient.API.Controllers.ChatController controller, string prompt)
    {
        var result = await controller.Prompt(OrchestratorHarness.Request(prompt), CancellationToken.None);
        Assert.Equal(200, result.Status);
        return JsonSerializer.SerializeToElement(result, RecordingChatEventSink.SerializerOptions).GetProperty("data");
    }
}

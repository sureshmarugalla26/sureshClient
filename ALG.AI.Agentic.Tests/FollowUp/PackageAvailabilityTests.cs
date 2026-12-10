using System.Text.Json;
using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Models.Chat;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// When nothing matches, the reply says what nearby IS available - found by a relaxed search - and
/// offers those departures; picking one searches exactly those dates.
/// </summary>
public sealed class PackageAvailabilityTests
{
    private static readonly DateOnly Today = FixedClock.Today; // 2026-10-14

    private static ChatInputs Searched() => new()
    {
        Origin = "JFK",
        Destination = "Aruba",
        DestinationCode = "AUA",
        DepartureDate = "2026-12-01",
        ReturnDate = "2026-12-04",
        Nights = "3",
        HotelThemes = "Adults Only",
        MinPrice = "1000"
    };

    private static Package Pkg(string departure, string returnDate, string nights, string price) => new()
    {
        DestinationName = "Aruba",
        DepartureDate = departure,
        ReturnDate = returnDate,
        Nights = nights,
        PackagePrice = price
    };

    // ---------------------------------------------------------------- the relaxed searches

    [Fact]
    public void Searches_ShouldDropTheDatesThenTheFilters_KeepingWhereAndWhen()
    {
        var searches = PackageAvailability.Searches(Searched(), Today);

        Assert.Equal(2, searches.Count);

        var sameMonth = searches[0];
        Assert.False(sameMonth.WithoutFilters);
        Assert.Equal("December", sameMonth.Inputs.Month);
        Assert.Null(sameMonth.Inputs.DepartureDate);
        Assert.Null(sameMonth.Inputs.ReturnDate);
        Assert.Null(sameMonth.Inputs.Nights);
        Assert.Equal("AUA", sameMonth.Inputs.DestinationCode);
        Assert.Equal("JFK", sameMonth.Inputs.Origin);
        Assert.Equal("Adults Only", sameMonth.Inputs.HotelThemes);
        Assert.Equal("2026-12-01", sameMonth.Inputs.CalStartDate); // this December, not every December
        Assert.Equal("2026-12-31", sameMonth.Inputs.CalEndDate);

        var noFilters = searches[1];
        Assert.True(noFilters.WithoutFilters);
        Assert.Equal("December", noFilters.Inputs.Month);
        Assert.Null(noFilters.Inputs.HotelThemes);
        Assert.Null(noFilters.Inputs.MinPrice);

        // The searched inputs are not changed.
        Assert.Equal("2026-12-01", Searched().DepartureDate);
    }

    [Fact]
    public void Searches_ShouldKeepReplacingTheSavedInputs()
    {
        var searched = Searched();
        searched.ReplaceSavedInputs = true;

        Assert.All(PackageAvailability.Searches(searched, Today), relaxed => Assert.True(relaxed.Inputs.ReplaceSavedInputs));
    }

    [Fact]
    public void Searches_ShouldSkipWhatWouldRepeatTheSearch()
    {
        // Month only, no length, no filters: every relaxation is the same search again.
        Assert.Empty(PackageAvailability.Searches(new ChatInputs { DestinationCode = "AUA", Month = "December" }, Today));

        // Month only with a filter: only the no-filter search is new.
        var withFilter = PackageAvailability.Searches(new ChatInputs { DestinationCode = "AUA", Month = "December", Amenities = "Spa" }, Today);
        Assert.True(Assert.Single(withFilter).WithoutFilters);
    }

    [Theory]
    [InlineData(null, "2026-12-01")]        // no destination: "anywhere" is not nearby
    [InlineData("AUA", null)]               // no time at all
    public void Searches_ShouldNeedAWhereAndAWhen(string? destination, string? departure)
    {
        Assert.Empty(PackageAvailability.Searches(new ChatInputs { DestinationCode = destination, DepartureDate = departure, Nights = "3" }, Today));
    }

    // ---------------------------------------------------------------- the month's next occurrence

    [Theory]
    // today | month | window
    [InlineData("2026-10-14", "December", "2026-12-01", "2026-12-31")]
    [InlineData("2026-10-14", "October", "2026-10-15", "2026-10-31")]      // this month: from tomorrow
    [InlineData("2026-10-14", "September", "2027-09-01", "2027-09-30")]    // passed: next year's
    [InlineData("2026-10-14", "Feb", "2027-02-01", "2027-02-28")]
    [InlineData("2027-10-14", "February", "2028-02-01", "2028-02-29")]     // leap year
    [InlineData("2026-10-31", "October", "2027-10-01", "2027-10-31")]      // last day of the month: next year's
    [InlineData("2026-10-14", "November 2026", "2026-11-01", "2026-11-30")]
    public void MonthWindow_ShouldBeTheNextBookableOccurrence(string today, string month, string start, string end)
    {
        var window = MCPClient.API.StateManagement.Chat.PackageVocabulary.MonthWindow(month, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture))!.Value;

        Assert.Equal(DateOnly.Parse(start, System.Globalization.CultureInfo.InvariantCulture), window.Start);
        Assert.Equal(DateOnly.Parse(end, System.Globalization.CultureInfo.InvariantCulture), window.End);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("soon")]
    public void MonthWindow_ShouldBeNull_ForNoMonth(string? month)
    {
        Assert.Null(MCPClient.API.StateManagement.Chat.PackageVocabulary.MonthWindow(month, Today));
    }

    [Fact]
    public void Upcoming_ShouldDropTripsThatHaveLeft()
    {
        var upcoming = PackageAvailability.Upcoming(
            [
                Pkg("2025-12-01", "2025-12-04", "3", "582"),  // last year's December (seen live)
                Pkg("2026-10-14", "2026-10-18", "4", "700"),  // today
                Pkg("2026-10-15", "2026-10-19", "4", "710"),  // tomorrow
                Pkg("", "", "", "800")                        // unknown date: kept, not hidden
            ],
            Today);

        Assert.Equal(["710", "800"], upcoming.Select(p => p.PackagePrice));
    }

    // ---------------------------------------------------------------- what was found

    [Fact]
    public void Describe_ShouldSummarise_AndOfferTheNearestDepartures()
    {
        var found = PackageAvailability.Describe(
            [
                Pkg("2026-12-12", "2026-12-17", "5", "1200.00"),
                Pkg("2026-12-03", "2026-12-07", "4", "980.50"),
                Pkg("2026-12-03", "2026-12-07", "4", "1010"),   // same departure: offered once
                Pkg("2026-12-20", "2026-12-27", "7", "1500"),
                Pkg("2026-11-28", "2026-12-02", "4", "1100")
            ],
            Searched(),
            withoutFilters: false,
            Today)!;

        Assert.Equal("Aruba has 5 packages in December, 4 to 7 nights, from $981 per person.", found.Sentence);
        Assert.Equal(
            ["Try Dec 3 to Dec 7, 2026 (4 nights)", "Try Nov 28 to Dec 2, 2026 (4 nights)", "Try Dec 12 to Dec 17, 2026 (5 nights)"],
            found.Options);

        // Highlighted as alternatives: a banner for what was relaxed, a note on each card.
        Assert.Equal("Closest matches · other dates and lengths in December", found.Note);
        Assert.Equal("Alternative · Dec 12 to Dec 17 · 5 nights", found.Packages[0].MatchNote);
        Assert.All(found.Packages, package => Assert.StartsWith("Alternative · ", package.MatchNote));
    }

    [Fact]
    public void Describe_ShouldNeverOfferAPastDeparture()
    {
        // Seen live: a December search returned last year's December packages.
        var found = PackageAvailability.Describe(
            [
                Pkg("2025-12-01", "2025-12-04", "3", "582"),
                Pkg("2025-12-07", "2025-12-11", "4", "600"),
                Pkg("2026-10-14", "2026-10-18", "4", "700"),   // today: not bookable
                Pkg("2026-12-05", "2026-12-09", "4", "900")
            ],
            Searched(),
            withoutFilters: false,
            Today)!;

        Assert.Equal("Aruba has 1 package in December, 4 nights, from $900 per person.", found.Sentence);
        Assert.Equal(["Try Dec 5 to Dec 9, 2026 (4 nights)"], found.Options);

        // Only past ones: nothing to offer, so no availability at all.
        Assert.Null(PackageAvailability.Describe([Pkg("2025-12-01", "2025-12-04", "3", "582")], Searched(), false, Today));
    }

    [Fact]
    public void Describe_ShouldSayWhenTheFiltersWereDropped()
    {
        var found = PackageAvailability.Describe([Pkg("2026-12-05", "2026-12-09", "4", "900")], Searched(), withoutFilters: true, Today)!;

        Assert.Equal("Aruba has 1 package in December without your filters, 4 nights, from $900 per person.", found.Sentence);
        Assert.Equal("Closest matches · without your filters: Adults Only, from $1,000", found.Note);
        Assert.Equal(["Try Dec 5 to Dec 9, 2026 (4 nights) without filters"], found.Options);
    }

    [Fact]
    public void Describe_ShouldIgnorePackagesItCannotRead()
    {
        Assert.Null(PackageAvailability.Describe([], Searched(), false, Today));
        Assert.Null(PackageAvailability.Describe(
            [Pkg("", "", "", ""), Pkg("2026-12-09", "2026-12-05", "4", "900"), Pkg("soon", "later", "4", "900")],
            Searched(),
            false,
            Today));

        // No price and no nights stated: no "from", nights from the dates.
        var found = PackageAvailability.Describe([Pkg("2026-12-05", "2026-12-09", "", "")], Searched(), false, Today)!;
        Assert.Equal("Aruba has 1 package in December, 4 nights.", found.Sentence);
    }

    // ---------------------------------------------------------------- the offered option, read back

    [Theory]
    [InlineData("Try Dec 3 to Dec 7, 2026 (4 nights)", "2026-12-03", "2026-12-07", false)]
    [InlineData("  try dec 3 to dec 7, 2026 (4 nights) without filters ", "2026-12-03", "2026-12-07", true)]
    [InlineData("Try Dec 28 to Jan 2, 2027 (5 nights)", "2026-12-28", "2027-01-02", false)] // across the new year
    [InlineData("Try Dec 3 to Dec 7, 2026 (1 night)", "2026-12-03", "2026-12-07", false)]
    public void Recognise_ShouldReadTheDepartureBack(string reply, string departure, string returnDate, bool withoutFilters)
    {
        var picked = PackageAvailability.Recognise(reply)!;

        Assert.Equal(departure, picked.DepartureDate);
        Assert.Equal(returnDate, picked.ReturnDate);
        Assert.Equal(withoutFilters, picked.WithoutFilters);
    }

    [Theory]
    [InlineData("Try a 5-night stay")]
    [InlineData("Try Dec 3 to Dec 7 (4 nights)")]       // no year
    [InlineData("Try Dec 31 to Feb 30, 2027 (4 nights)")] // no such day
    [InlineData("")]
    [InlineData(null)]
    public void Recognise_ShouldIgnoreAnythingElse(string? reply)
    {
        Assert.Null(PackageAvailability.Recognise(reply));
    }

    [Fact]
    public void Option_ShouldNeverUseASpacedDash()
    {
        var option = PackageAvailability.Option(new DateOnly(2026, 12, 3), new DateOnly(2026, 12, 7), 4, false);

        Assert.DoesNotMatch(@"\s[-–—]\s", option); // the front end splits labels on these
        Assert.Equal("2026-12-03", PackageAvailability.Recognise(option)!.DepartureDate);
    }

    // ---------------------------------------------------------------- end to end

    [Fact]
    public async Task EmptySearch_ShouldOfferWhatIsAvailable_ThenSearchThePickedDeparture()
    {
        // Arrange: the exact search finds nothing; the same-month search finds two.
        var available = JsonSerializer.Serialize(new[]
        {
            // Hotel and destination codes: packages without them are not packages (ExtractPackageData).
            new { hotelCode = "H1", destinationCode = "AUA", destinationName = "Aruba", departureDate = "2026-12-03", returnDate = "2026-12-07", nights = "4", packagePrice = "980" },
            new { hotelCode = "H2", destinationCode = "AUA", destinationName = "Aruba", departureDate = "2026-12-12", returnDate = "2026-12-17", nights = "5", packagePrice = "1200" }
        });
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.PackagesResults.Enqueue("[]");
        tools.PackagesResults.Enqueue(available);
        tools.PackagesResult = available; // the picked departure's search
        var turn = 0;
        var harness = new OrchestratorHarness(
            UserIntent.Package,
            toolSource: tools,
            intentService: new GatedIntentService(() => turn == 1 ? UserIntent.Package : UserIntent.General),
            packageExtractService: new CountingPackageExtractService(() => turn == 1
                ? new PackageExtractionResult { DestinationName = "Aruba", DestinationCode = "AUA", DepartureDate = "2026-12-01", ReturnDate = "2026-12-04" }
                : new PackageExtractionResult()));
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        // Act
        turn = 1;
        var empty = await Chat(controller, "Aruba Dec 1 to Dec 4");
        turn = 2;
        var picked = await Chat(controller, "Try Dec 3 to Dec 7, 2026 (4 nights)");

        // Assert: the empty reply names what is available and offers it first.
        Assert.Equal(
            "I couldn't find any packages to Aruba for Dec 1 to Dec 4, 2026 (3 nights), but Aruba has 2 packages in December, 4 to 5 nights, from $980 per person. Here they are.",
            empty.GetProperty("assistant").GetString());

        // The packages it says exist are shown as the reply's cards, not only described - and
        // highlighted as alternatives.
        Assert.Equal(2, empty.GetProperty("packages").GetArrayLength());
        Assert.Equal("Closest matches · other dates and lengths in December", empty.GetProperty("packagesNote").GetString());
        Assert.Equal("Alternative · Dec 3 to Dec 7 · 4 nights", empty.GetProperty("packages")[0].GetProperty("matchNote").GetString());

        // A real match carries no note and no badges.
        Assert.False(picked.TryGetProperty("packagesNote", out _));
        Assert.False(picked.GetProperty("packages")[0].TryGetProperty("matchNote", out _));
        Assert.Equal(PackageNoResults.AvailableQuestion, empty.GetProperty("followUpQuestion").GetString());
        var options = empty.GetProperty("followupOptions").EnumerateArray().Select(o => o.GetProperty("question").GetString()).ToList();
        Assert.Equal("Try Dec 3 to Dec 7, 2026 (4 nights)", options[0]);
        Assert.Equal("Try Dec 12 to Dec 17, 2026 (5 nights)", options[1]);
        Assert.Contains("Change dates (Dec 1 to Dec 4, 2026 · 3 nights)", options);

        // And picking it searches exactly those dates, which finds packages.
        Assert.Equal(3, tools.ToolInvocations);
        Assert.Contains("\"DepartureDate\":\"2026-12-03\"", tools.PackageSearches[2]);
        Assert.Contains("\"ReturnDate\":\"2026-12-07\"", tools.PackageSearches[2]);
        Assert.Contains("\"Nights\":\"4\"", tools.PackageSearches[2]);
        Assert.Equal(2, picked.GetProperty("packages").GetArrayLength());

        // Every search - the first, the relaxed one, the picked one - replaces the session's saved
        // inputs rather than merging into them: a merge kept "7 nights" and "beachfront" forever.
        Assert.All(tools.PackageSearches, search => Assert.Contains("\"ReplaceSavedInputs\":true", search));
        Assert.Contains("\"Nights\":null", tools.PackageSearches[1]); // the relaxed search really clears nights
    }

    [Fact]
    public async Task EmptySearch_WithNothingNearby_ShouldFallBackToTheFilterChanges()
    {
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.PackagesResult = "[]";
        var harness = new OrchestratorHarness(
            UserIntent.Package,
            toolSource: tools,
            packageExtractService: new CountingPackageExtractService(() =>
                new PackageExtractionResult { DestinationName = "Aruba", DestinationCode = "AUA", DepartureDate = "2026-12-01", ReturnDate = "2026-12-04" }));
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        var empty = await Chat(controller, "Aruba Dec 1 to Dec 4");

        Assert.Equal(2, tools.ToolInvocations); // the search, then one same-month search (no filters to drop)
        Assert.EndsWith("Availability changes often, so a small change usually helps.", empty.GetProperty("assistant").GetString());
        Assert.Equal(PackageNoResults.Question, empty.GetProperty("followUpQuestion").GetString());
    }

    [Fact]
    public async Task MonthOnlySearch_ShouldSendTheMonthsNextOccurrence_AndHidePastTrips()
    {
        // The search's month filter has no year: "December" also returned last year's December.
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.PackagesResult = JsonSerializer.Serialize(new[]
        {
            new { hotelCode = "H1", destinationCode = "PUJ", destinationName = "Punta Cana", departureDate = "2025-12-01", returnDate = "2025-12-04", nights = "3", packagePrice = "582" },
            new { hotelCode = "H2", destinationCode = "PUJ", destinationName = "Punta Cana", departureDate = "2026-12-05", returnDate = "2026-12-09", nights = "4", packagePrice = "900" }
        });
        var harness = new OrchestratorHarness(
            UserIntent.Package,
            toolSource: tools,
            packageExtractService: new CountingPackageExtractService(() =>
                new PackageExtractionResult { DestinationName = "Punta Cana", Month = "December" }));
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        var data = await Chat(controller, "Punta Cana in December");

        Assert.Contains("\"CalStartDate\":\"2026-12-01\"", tools.PackageSearches[0]);
        Assert.Contains("\"CalEndDate\":\"2026-12-31\"", tools.PackageSearches[0]);
        Assert.Equal(1, data.GetProperty("packages").GetArrayLength());   // last year's trip hidden
        Assert.StartsWith("Great news! I found 1 package in Punta Cana in December, starting from just $900", data.GetProperty("assistant").GetString());
    }

    [Theory]
    [InlineData(false, "Closest matches for your dates")]
    [InlineData(true, null)]
    public async Task Chat_ShouldNoteClosestMatches_WhenServerSaysNotExact(bool isPackagesExist, string? expectedNote)
    {
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.PackagesResult = JsonSerializer.Serialize(new[]
        {
            new { hotelCode = "H2", destinationCode = "PUJ", destinationName = "Punta Cana", departureDate = "2026-12-05", returnDate = "2026-12-09", nights = "4", packagePrice = "900", isPackagesExist }
        });
        var harness = new OrchestratorHarness(
            UserIntent.Package,
            toolSource: tools,
            packageExtractService: new CountingPackageExtractService(() =>
                new PackageExtractionResult { DestinationName = "Punta Cana", Month = "December" }));
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        var data = await Chat(controller, "Punta Cana in December");

        Assert.Equal(1, data.GetProperty("packages").GetArrayLength());
        Assert.Equal(expectedNote, data.TryGetProperty("packagesNote", out var note) ? note.GetString() : null);
    }

    private static async Task<JsonElement> Chat(MCPClient.API.Controllers.ChatController controller, string prompt)
    {
        var result = await controller.Prompt(OrchestratorHarness.Request(prompt), CancellationToken.None);
        Assert.Equal(200, result.Status);
        return JsonSerializer.SerializeToElement(result, RecordingChatEventSink.SerializerOptions).GetProperty("data");
    }
}

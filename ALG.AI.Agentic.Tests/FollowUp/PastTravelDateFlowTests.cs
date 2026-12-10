using System.Text.Json;
using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Models.Chat;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Past travel dates and months, end to end through the real ChatController, AgentOrchestrator,
/// ConversationStateManager and package state manager: a period that is over is asked for again,
/// never searched and never quietly moved, and the rest of the trip survives the correction.
/// The harness clock is 2026-10-14.
/// </summary>
public sealed class PastTravelDateFlowTests
{
    // ================================================================
    // Past periods: asked for, the package tool never called
    // ================================================================

    [Fact]
    public async Task PastDeparture_ShouldAskForNewDates_AndNotSearch()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.DepartureDate = "2026-10-01";
        trip.Next.Nights = "4";

        // Act
        var reply = await trip.Say("packages to Cancun on October 1, 2026 for 4 nights");

        // Assert
        Assert.Empty(trip.Tools.PackageSearches);
        Assert.Equal("Your selected travel month (October 1, 2026) has already passed. When would you like to travel instead?", reply.FollowUpQuestion);
        Assert.Equal(FollowUpComponentCodes.TravelDates, reply.FollowUpComponent?.SuggestionCd);
        Assert.Null(trip.State.PackageState!.DepartureDate);
        Assert.Equal("CUN", trip.State.PackageState.DestinationCode);
    }

    [Fact]
    public async Task PastDateRange_ShouldNameBothDates_AndNotMoveThemToNextYear()
    {
        // Arrange: January 2026 plus a year is within reach, so this range used to be searched as January 2027.
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.DepartureDate = "2026-01-05";
        trip.Next.ReturnDate = "2026-01-09";

        // Act
        var reply = await trip.Say("Show me packages to Cancun from 2026-01-05 to 2026-01-09");

        // Assert
        Assert.Empty(trip.Tools.PackageSearches);
        Assert.Equal(
            "Your selected travel month (January 5–9, 2026) has already passed. When would you like to travel instead?",
            reply.FollowUpQuestion);
        Assert.Null(trip.State.PackageState!.DepartureDate);
        Assert.Null(trip.State.PackageState.ReturnDate);
    }

    [Fact]
    public async Task PastMonth_ShouldAskForAFutureMonth_AndNotSearch()
    {
        // Arrange: the model, told to keep months in the future, returns the month without its year.
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.Month = "December";

        // Act
        var reply = await trip.Say("Show me packages to Cancun December 2025");

        // Assert
        Assert.Empty(trip.Tools.PackageSearches);
        Assert.Equal("Your selected travel month (December 2025) has already passed. When would you like to travel instead?", reply.FollowUpQuestion);
        Assert.Equal(FollowUpComponentCodes.TravelDates, reply.FollowUpComponent?.SuggestionCd);
        Assert.Null(trip.State.PackageState!.Month);
        Assert.Equal("CUN", trip.State.PackageState.DestinationCode);
    }

    // ================================================================
    // Valid periods: searched exactly as before
    // ================================================================

    [Theory]
    [InlineData("October", "Cancun October 2026")]   // this month, days still bookable
    [InlineData("December", "Cancun December 2026")] // a future month
    [InlineData("December", "Cancun in December")]   // no year: next December, as before
    public async Task CurrentOrFutureMonth_ShouldSearch(string month, string prompt)
    {
        // Arrange
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.Month = month;

        // Act
        var reply = await trip.Say(prompt);

        // Assert
        Assert.Single(trip.Tools.PackageSearches);
        Assert.Equal(month, trip.LastSearch().GetProperty("Month").GetString());
        Assert.DoesNotContain("already passed", reply.FollowUpQuestion, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FutureDateRange_ShouldSearchWithThoseDates()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.DepartureDate = "2026-12-01";
        trip.Next.ReturnDate = "2026-12-05";

        // Act
        await trip.Say("Show me packages to Cancun from 2026-12-01 to 2026-12-05");

        // Assert
        Assert.Single(trip.Tools.PackageSearches);
        var search = trip.LastSearch();
        Assert.Equal("2026-12-01", search.GetProperty("DepartureDate").GetString());
        Assert.Equal("2026-12-05", search.GetProperty("ReturnDate").GetString());
    }

    [Fact]
    public async Task MissingDates_ShouldAskAsBefore_WithoutSayingAnythingPassed()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = Cancun();

        // Act
        var reply = await trip.Say("Show me packages to Cancun");

        // Assert
        Assert.Empty(trip.Tools.PackageSearches);
        Assert.Contains("TravelDate", trip.State.PackageState!.MissingArguments);
        Assert.Null(trip.State.PackageState.PastTravelDate);
        Assert.Null(trip.State.PackageState.PastTravelMonth);
        Assert.DoesNotContain("already passed", reply.FollowUpQuestion, StringComparison.Ordinal);
    }

    // ================================================================
    // Correction: the next answer resumes the same trip
    // ================================================================

    [Fact]
    public async Task CorrectedDates_ShouldSearch_KeepingEveryOtherPreference()
    {
        // Arrange: a past range with a budget, a rating and an adults-only theme.
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.DepartureDate = "2026-10-01";
        trip.Next.ReturnDate = "2026-10-05";
        trip.Next.MaximumPrice = "3000";
        trip.Next.MinHotelRating = "4";
        trip.Next.HotelThemes = "Adults Only";
        await trip.Say("Cancun adults only 4 star under $3000 from October 1, 2026 to October 5, 2026");
        Assert.Empty(trip.Tools.PackageSearches);

        // Act: the guest answers with future dates only.
        trip.Next = new PackageExtractionResult { DepartureDate = "2026-12-01", ReturnDate = "2026-12-05" };
        var reply = await trip.Say("December 1, 2026 to December 5, 2026");

        // Assert
        Assert.Single(trip.Tools.PackageSearches);
        var search = trip.LastSearch();
        Assert.Equal("CUN", search.GetProperty("DestinationCode").GetString());
        Assert.Equal("2026-12-01", search.GetProperty("DepartureDate").GetString());
        Assert.Equal("2026-12-05", search.GetProperty("ReturnDate").GetString());
        Assert.Equal("3000", search.GetProperty("MaxPrice").GetString());
        Assert.Equal("4", search.GetProperty("MinHotelRating").GetString());
        Assert.Equal("Adults Only", trip.State.PackageState!.HotelThemes);
        Assert.Null(trip.State.PackageState.PastTravelDate);
        Assert.DoesNotContain("already passed", reply.FollowUpQuestion, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CorrectedMonth_ShouldSearch_KeepingTheDestination()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.Month = "December";
        await trip.Say("Show me packages to Cancun December 2025");
        Assert.Empty(trip.Tools.PackageSearches);

        // Act
        trip.Next = new PackageExtractionResult { Month = "January" };
        await trip.Say("January 2027");

        // Assert
        Assert.Single(trip.Tools.PackageSearches);
        var search = trip.LastSearch();
        Assert.Equal("CUN", search.GetProperty("DestinationCode").GetString());
        Assert.Equal("January", search.GetProperty("Month").GetString());
        Assert.Null(trip.State.PackageState!.PastTravelMonth);
    }

    // ================================================================
    // Beyond the booking window (today + 330 days: 2027-09-09 here)
    // ================================================================

    [Fact]
    public async Task MonthBeyondTheWindow_ShouldBeAskedFor_NotSearchedAsThisYearsMonth()
    {
        // Arrange: the model keeps only "December", which a month search reads as December 2026.
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.Month = "December";

        // Act
        var reply = await trip.Say("Show me packages to Cancun December 2027");

        // Assert
        Assert.Empty(trip.Tools.PackageSearches);
        Assert.Equal(
            "Your selected travel month (December 2027) is beyond our booking window. When would you like to travel instead?",
            reply.FollowUpQuestion);
        Assert.Equal(FollowUpComponentCodes.TravelDates, reply.FollowUpComponent?.SuggestionCd);
        Assert.Null(trip.State.PackageState!.Month);
        Assert.Equal("CUN", trip.State.PackageState.DestinationCode);

        // Act: a bookable month resumes the same trip.
        trip.Next = new PackageExtractionResult { Month = "March" };
        await trip.Say("March 2027");

        // Assert
        Assert.Single(trip.Tools.PackageSearches);
        Assert.Equal("March", trip.LastSearch().GetProperty("Month").GetString());
        Assert.Equal("CUN", trip.LastSearch().GetProperty("DestinationCode").GetString());
    }

    [Fact]
    public async Task DateBeyondTheWindow_ShouldBeAskedFor_AndNotSearched()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.DepartureDate = "2027-12-10";
        trip.Next.ReturnDate = "2027-12-15";

        // Act
        var reply = await trip.Say("Cancun from 2027-12-10 to 2027-12-15");

        // Assert
        Assert.Empty(trip.Tools.PackageSearches);
        Assert.Equal(
            "Your selected travel dates (December 10–15, 2027) are beyond our booking window. When would you like to travel instead?",
            reply.FollowUpQuestion);
        Assert.Null(trip.State.PackageState!.DepartureDate);
    }

    [Fact]
    public async Task MonthPartlyInsideTheWindow_ShouldSearch()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.Month = "September";

        // Act
        await trip.Say("Cancun September 2027");

        // Assert
        Assert.Single(trip.Tools.PackageSearches);
        Assert.Equal("September", trip.LastSearch().GetProperty("Month").GetString());
    }

    // ================================================================
    // Typed dates the model missed or misread
    // ================================================================

    [Fact]
    public async Task TypedPastDate_ShouldBeAskedFor_AndATypedFutureDateResumeTheSearch()
    {
        // Arrange: the model misreads "12-12-25" as this year's December 12.
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.DepartureDate = "2026-12-12";
        trip.Next.Nights = "5";

        // Act
        var first = await trip.Say("Show me Cancun packages for 12-12-25 for 5 nights");

        // Assert: asked, not searched.
        Assert.Empty(trip.Tools.PackageSearches);
        Assert.Equal("Your selected travel month (December 12, 2025) has already passed. When would you like to travel instead?", first.FollowUpQuestion);

        // Act: the answer is a bare numeric date the model does not extract at all.
        trip.Next = new PackageExtractionResult();
        var second = await trip.Say("25-12-26");

        // Assert
        Assert.Single(trip.Tools.PackageSearches);
        var search = trip.LastSearch();
        Assert.Equal("CUN", search.GetProperty("DestinationCode").GetString());
        Assert.Equal("2026-12-25", search.GetProperty("DepartureDate").GetString());
        Assert.Equal("2026-12-30", search.GetProperty("ReturnDate").GetString());
        Assert.Equal("5", search.GetProperty("Nights").GetString());
        Assert.DoesNotContain("already passed", second.FollowUpQuestion, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AmbiguousSlashDate_ShouldAskWhichWasMeant_AndNotSearch()
    {
        // Arrange: the model picks one reading; it is not trusted.
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.DepartureDate = "2027-03-04";

        // Act
        var reply = await trip.Say("Cancun packages 03/04/2027");

        // Assert
        Assert.Empty(trip.Tools.PackageSearches);
        Assert.Equal("Which date did you mean: March 4, 2027 or April 3, 2027?", reply.FollowUpQuestion);
        Assert.Equal(FollowUpComponentCodes.TravelDates, reply.FollowUpComponent?.SuggestionCd);
        Assert.Null(trip.State.PackageState!.DepartureDate);
        Assert.Equal("CUN", trip.State.PackageState.DestinationCode);
    }

    [Fact]
    public async Task UnrelatedNumbers_ShouldNotBeReadAsDates()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.Month = "December";
        trip.Next.MaximumPrice = "2500";
        trip.Next.Nights = "5";

        // Act
        // (A phone number is left to the unit tests: the PII check stops the turn before any search.)
        var reply = await trip.Say("Cancun in December for 2 adults, 5 nights, under $2,500, 4.5 star, 1-2 rooms");

        // Assert
        Assert.Single(trip.Tools.PackageSearches);
        var search = trip.LastSearch();
        Assert.Equal("December", search.GetProperty("Month").GetString());
        Assert.Equal(JsonValueKind.Null, search.GetProperty("DepartureDate").ValueKind);
        Assert.DoesNotContain("already passed", reply.FollowUpQuestion, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DateFromPastExperience_ShouldNotBeTheTrip()
    {
        // Arrange: the model takes the remembered date as the departure and misses the month.
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.DepartureDate = "2025-12-12";

        // Act
        var reply = await trip.Say("We went to Cancun on 12-12-2025 and loved it, show me packages for December 2026");

        // Assert
        Assert.Single(trip.Tools.PackageSearches);
        var search = trip.LastSearch();
        Assert.Equal("December", search.GetProperty("Month").GetString());
        Assert.Equal(JsonValueKind.Null, search.GetProperty("DepartureDate").ValueKind);
        Assert.DoesNotContain("already passed", reply.FollowUpQuestion, StringComparison.Ordinal);
    }

    private static PackageExtractionResult Cancun() => new() { DestinationCode = "CUN", DestinationName = "Cancun" };

    /// <summary>A real package flow: real package state manager, scripted extraction, fake package tool.</summary>
    private sealed class Trip
    {
        public Trip()
        {
            Tools = FakeMcpToolSource.WithShellyTools();
            Harness = new OrchestratorHarness(
                UserIntent.Package,
                toolSource: Tools,
                packageExtractService: new CountingPackageExtractService(() => Next));
        }

        public PackageExtractionResult Next { get; set; } = new();

        public FakeMcpToolSource Tools { get; }

        public OrchestratorHarness Harness { get; }

        public ConversationState State => Harness.Memory.Get(OrchestratorHarness.SessionId)!;

        public JsonElement LastSearch() => JsonDocument.Parse(Tools.PackageSearches[^1]).RootElement;

        public async Task<ChatResponseData> Say(string message)
        {
            var (controller, _, _) = Harness.Controller(CancellationToken.None);
            var result = await controller.Prompt(OrchestratorHarness.Request(message), CancellationToken.None);
            Assert.Equal(200, result.Status);
            return Assert.IsType<ChatResponseData>(result.Data);
        }
    }
}

using System.Globalization;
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
using MCPClient.API.StateManagement.Services;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// The supplementary past-period check (<see cref="PackagePastPeriods"/>): years and relative periods
/// the existing date checks do not read, resolved against today, asked for in the one past-period
/// response and never searched. Unit cases run on Monday 2026-11-23; the flow cases on the harness
/// clock, Wednesday 2026-10-14.
/// </summary>
public sealed class PastTravelPeriodTests
{
    private static readonly DateOnly Today = new(2026, 11, 23);

    // ---------------------------------------------------------------- what is read

    [Theory]
    [InlineData("Show me packages to Cancun in 2025", "2025")]
    [InlineData("Cancun packages for 2024", "2024")]
    [InlineData("Cancun during 2025 please", "2025")]
    [InlineData("our 2025 vacation to Cancun", "2025")]
    [InlineData("Cancun packages last year", "2025")]
    [InlineData("Cancun packages for last month", "October 2026")]
    [InlineData("Cancun packages for last week", "November 16–22, 2026")]     // the Monday-to-Sunday week before this one
    [InlineData("Cancun packages for last weekend", "November 21–22, 2026")]
    [InlineData("Cancun packages for yesterday", "November 22, 2026")]
    [InlineData("Give me for previous month", "October 2026")]
    [InlineData("Cancun for the prior month", "October 2026")]
    [InlineData("Cancun previous week", "November 16–22, 2026")]
    [InlineData("Cancun previous weekend", "November 21–22, 2026")]
    [InlineData("Cancun previous year", "2025")]
    [InlineData("Cancun prior year", "2025")]
    public void FirstPastPeriod_ShouldResolveYearsAndRelativePeriods(string prompt, string expected)
    {
        Assert.Equal(expected, PackagePastPeriods.FirstPastPeriod(prompt, Today));
    }

    [Theory]
    [InlineData("Cancun packages in 2026")]                          // this year: not past
    [InlineData("Cancun packages in 2027")]                          // future: not this check's
    [InlineData("Cancun packages next year")]
    [InlineData("Cancun packages next month")]
    [InlineData("Cancun the last week of December")]                 // a part of a month, not the week gone
    [InlineData("Cancun the last weekend in March")]
    [InlineData("Cancun the previous week of December")]
    [InlineData("Cancun for 2 adults under 2000, 4.5 star, 5 nights")] // a budget, not a year
    [InlineData("Cancun budget for 2025 dollars")]
    [InlineData("Cancun under $2025")]
    [InlineData("Cancun for 2019")]                                  // before 2020: read as an amount, not a year
    [InlineData("Last year we went to Cancun and loved it")]         // past experience
    [InlineData("We went to Cancun last year")]
    [InlineData("Cancun was great last month")]
    [InlineData("Show me packages to Cancun")]
    public void FirstPastPeriod_ShouldReadNothing_WhenNoPastTravelPeriodIsAsked(string prompt)
    {
        Assert.Null(PackagePastPeriods.FirstPastPeriod(prompt, Today));
    }

    [Theory]
    [InlineData("Cancun December 2025 like last year")]  // an explicit month: the existing check's to judge
    [InlineData("Cancun 12-12-25, same as last year")]
    [InlineData("Cancun 03/04/2026 last year")]
    public void DropPastPeriod_ShouldLeaveExplicitDatesAndMonthsToTheExistingChecks(string prompt)
    {
        var current = new PackageExtractionResult { Month = "December" };

        Assert.False(PackagePastPeriods.DropPastPeriod(current, prompt, Today, out var period));
        Assert.Null(period);
        Assert.Equal("December", current.Month);
    }

    [Fact]
    public void DropPastPeriod_ShouldClearTheWhen_WhenThePeriodHasPassed()
    {
        // The model read "last month" as a month name, which a month search would take as next October.
        var current = new PackageExtractionResult { DestinationName = "Cancun", Month = "October", Nights = "5" };

        var ask = PackagePastPeriods.DropPastPeriod(current, "Cancun packages for last month", Today, out var period);

        Assert.True(ask);
        Assert.Equal("October 2026", period);
        Assert.Null(current.Month);
        Assert.Null(current.DepartureDate);
        Assert.Equal("Cancun", current.DestinationName);
        Assert.Equal("5", current.Nights);
    }

    [Theory]
    [InlineData("2025")]
    [InlineData("October 2026")]
    [InlineData("November 16–22, 2026")]
    public void PastPeriodQuestion_ShouldUseTheExactResponse(string period)
    {
        Assert.Equal(
            $"Your selected travel month ({period}) has already passed. When would you like to travel instead?",
            PackageTripDates.PastPeriodQuestion(period));
    }

    // ---------------------------------------------------------------- end to end

    [Theory]
    [InlineData("Show me packages to Cancun in 2025", "2025")]
    [InlineData("Show me packages to Cancun last year", "2025")]
    [InlineData("Show me packages to Cancun last month", "September 2026")]
    [InlineData("Give me for previous month", "September 2026")]
    [InlineData("Show me packages to Cancun for last week", "October 5–11, 2026")]
    [InlineData("Show me packages to Cancun for yesterday", "October 13, 2026")]
    public async Task PastPeriod_ShouldBeAskedFor_AndNotSearched(string prompt, string period)
    {
        // Arrange: the model reads no "when" from these words.
        var trip = new Trip();
        trip.Next = Cancun();

        // Act
        var reply = await trip.Say(prompt);

        // Assert
        Assert.Empty(trip.Tools.PackageSearches);
        Assert.Equal($"Your selected travel month ({period}) has already passed. When would you like to travel instead?", reply.FollowUpQuestion);
        Assert.Equal(FollowUpComponentCodes.TravelDates, reply.FollowUpComponent?.SuggestionCd);
        Assert.Equal("CUN", trip.State.PackageState!.DestinationCode);
    }

    [Fact]
    public async Task PastYear_ThenAFutureMonth_ShouldResumeTheSameTrip()
    {
        // Arrange: a past year with a budget and nights.
        var trip = new Trip();
        trip.Next = Cancun();
        trip.Next.MaximumPrice = "3000";
        trip.Next.Nights = "5";
        await trip.Say("Cancun in 2025 for 5 nights under $3000");
        Assert.Empty(trip.Tools.PackageSearches);

        // Act
        trip.Next = new PackageExtractionResult { Month = "December" };
        var reply = await trip.Say("December 2026");

        // Assert
        Assert.Single(trip.Tools.PackageSearches);
        var search = trip.LastSearch();
        Assert.Equal("CUN", search.GetProperty("DestinationCode").GetString());
        Assert.Equal("December", search.GetProperty("Month").GetString());
        Assert.Equal("3000", search.GetProperty("MaxPrice").GetString());
        Assert.Equal("5", search.GetProperty("Nights").GetString());
        Assert.DoesNotContain("already passed", reply.FollowUpQuestion, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Cancun next year in March", "March")]                     // future: searched as before
    [InlineData("Last year we went to Cancun and loved it, show me packages for December", "December")]
    [InlineData("Cancun the last week of December", "December")]
    public async Task FutureOrUnrelatedPeriods_ShouldSearchAsBefore(string prompt, string month)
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

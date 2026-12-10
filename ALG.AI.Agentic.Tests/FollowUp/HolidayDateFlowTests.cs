using System.Text.Json;
using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.Origin;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Models.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Spec 0015, end to end through the real ChatController, AgentOrchestrator, ConversationStateManager and
/// package state manager: a holiday named in a trip request is the departure date the package tool gets.
/// The harness clock is 2026-10-14.
/// </summary>
public sealed class HolidayDateFlowTests
{
    // ================================================================
    // AC1 / AC2
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldSearchFromHoliday_WhenNightsKnown()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = Aruba();
        trip.Next.Nights = "7";

        // Act
        await trip.Say("packages to Aruba on Christmas Day for 7 nights");

        // Assert
        var search = trip.LastSearch();
        Assert.Equal("2026-12-25", search.GetProperty("DepartureDate").GetString());
        Assert.Equal("2027-01-01", search.GetProperty("ReturnDate").GetString());
        Assert.Equal(JsonValueKind.Null, search.GetProperty("Month").ValueKind);
    }

    [Fact]
    public async Task PromptRoute_ShouldDepartOnHolidayWithoutReturn_WhenNoNights()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = Aruba();

        // Act
        await trip.Say("Aruba over Thanksgiving");

        // Assert
        var search = trip.LastSearch();
        Assert.Equal("2026-11-26", search.GetProperty("DepartureDate").GetString());
        Assert.Equal(JsonValueKind.Null, search.GetProperty("ReturnDate").ValueKind);
        Assert.Equal(JsonValueKind.Null, search.GetProperty("Nights").ValueKind);
        Assert.Equal(JsonValueKind.Null, search.GetProperty("Month").ValueKind);
        Assert.Empty(trip.State.PackageState!.MissingArguments);
        Assert.False(trip.State.PackageState.NeedsTravelDates);
    }

    // ================================================================
    // AC6
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldReplaceDatesAndMonth_WhenHolidayChangesSearchedTrip()
    {
        // Arrange: a searched trip - 2027-03-01 to 2027-03-08, March, 7 nights.
        var trip = new Trip();
        trip.Next = Aruba();
        trip.Next.DepartureDate = "2027-03-01";
        trip.Next.ReturnDate = "2027-03-08";
        trip.Next.Month = "March";
        trip.Next.Nights = "7";
        await trip.Say("7 nights in Aruba from March 1");
        var first = trip.LastSearch();
        Assert.Equal("2027-03-08", first.GetProperty("ReturnDate").GetString());
        Assert.Equal("March", first.GetProperty("Month").GetString());
        var searches = trip.Tools.PackageSearches.Count;

        // Act: the model reads nothing from the message; the holiday does the work.
        trip.Next = new PackageExtractionResult();
        await trip.Say("make it Christmas instead");

        // Assert
        Assert.Equal(searches + 1, trip.Tools.PackageSearches.Count);
        var search = trip.LastSearch();
        Assert.Equal("2026-12-25", search.GetProperty("DepartureDate").GetString());
        Assert.Equal("2027-01-01", search.GetProperty("ReturnDate").GetString());
        Assert.Equal(JsonValueKind.Null, search.GetProperty("Month").ValueKind);
    }

    // ================================================================
    // AC16
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldKeepPickedDate_WhenHolidayNamed()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = Aruba();

        // Act: the calendar sent 2026-12-20; the words say Christmas.
        await trip.Say("Christmas in Aruba", departureDate: "2026-12-20");

        // Assert
        Assert.Equal("2026-12-20", trip.LastSearch().GetProperty("DepartureDate").GetString());
    }

    // ================================================================
    // AC17
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldNotChangeDates_WhenAskingAboutHoliday()
    {
        // Arrange: a searched trip departing 2027-03-01.
        var trip = new Trip();
        trip.Next = Aruba();
        trip.Next.DepartureDate = "2027-03-01";
        trip.Next.ReturnDate = "2027-03-08";
        await trip.Say("7 nights in Aruba from March 1");
        trip.Next = new PackageExtractionResult();

        // Act / Assert: a question about the holiday leaves the dates alone...
        await trip.Say("Is Christmas dinner included?");
        Assert.Equal("2027-03-01", trip.State.PackageState!.PackageParameters.DepartureDate);

        // ...and a trip request for it sets them.
        await trip.Say("Do you have packages on Christmas?");
        Assert.Equal("2026-12-25", trip.State.PackageState!.PackageParameters.DepartureDate);
    }

    // ================================================================
    // AC18
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldUseSecondHolidayAsReturn()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = Aruba();

        // Act
        await trip.Say("Christmas to New Year's in Aruba");

        // Assert
        var search = trip.LastSearch();
        Assert.Equal("2026-12-25", search.GetProperty("DepartureDate").GetString());
        Assert.Equal("2027-01-01", search.GetProperty("ReturnDate").GetString());
        Assert.Equal("7", search.GetProperty("Nights").GetString());
    }

    // ================================================================
    // AC20
    // ================================================================

    [Fact]
    public async Task PowerReview_ShouldKeepPickedDate_WhenHolidayNamed()
    {
        // Arrange
        var trip = new Trip(UserIntent.PowerReview);
        trip.Next = Aruba();

        // Act: a review turn; the calendar sent 2026-12-20, the words say Christmas.
        await trip.Send("Christmas reviews for Aruba resorts", departureDate: "2026-12-20");

        // Assert
        Assert.Equal("2026-12-20", trip.State.PackageState!.PackageParameters.DepartureDate);
    }

    [Fact]
    public async Task PromptRoute_ShouldKeepDates_WhenOriginReSearchNamesHoliday()
    {
        // Arrange: a searched, ready trip 2027-03-01 to 2027-03-08 from JFK.
        var trip = new Trip(origins: TestOrigins.Settings());
        trip.Next = Aruba();
        trip.Next.DepartureDate = "2027-03-01";
        trip.Next.ReturnDate = "2027-03-08";
        await trip.Say("7 nights in Aruba from March 1");
        trip.Next = Aruba();
        var searches = trip.Tools.PackageSearches.Count;

        // Act: rev 4 - an origin re-search reads nothing new from the message, holidays included. The cue
        // only takes an airport after "to", so the "from ..." part is the one place a holiday can appear.
        await trip.Say("change origin from Christmas to MLI");

        // Assert: searched again from MLI, on the same dates.
        Assert.Equal(searches + 1, trip.Tools.PackageSearches.Count);
        var search = trip.LastSearch();
        Assert.Equal("MLI", search.GetProperty("Origin").GetString());
        Assert.Equal("2027-03-01", search.GetProperty("DepartureDate").GetString());
        Assert.Equal("2027-03-08", search.GetProperty("ReturnDate").GetString());
    }

    // ================================================================
    // SCAFFOLD
    // ================================================================

    private static PackageExtractionResult Aruba() => new() { DestinationCode = "AUA", DestinationName = "Aruba" };

    /// <summary>A real package flow: real package state manager, scripted extraction, fake package tool.</summary>
    private sealed class Trip
    {
        public Trip(UserIntent intent = UserIntent.Package, OriginSettings? origins = null)
        {
            Tools = FakeMcpToolSource.WithShellyTools();
            Harness = new OrchestratorHarness(
                intent,
                toolSource: Tools,
                packageExtractService: new CountingPackageExtractService(() => Next),
                origins: origins);
        }

        public PackageExtractionResult Next { get; set; } = new();

        public FakeMcpToolSource Tools { get; }

        public OrchestratorHarness Harness { get; }

        public ConversationState State => Harness.Memory.Get(OrchestratorHarness.SessionId)!;

        public JsonElement LastSearch() => JsonDocument.Parse(Tools.PackageSearches[^1]).RootElement;

        public async Task<ChatResponseData> Say(string message, string? departureDate = null)
        {
            var result = await Send(message, departureDate);
            Assert.Equal(200, result.Status);
            return Assert.IsType<ChatResponseData>(result.Data);
        }

        /// <summary>One turn through the controller, whatever the reply (a review turn has no scripted answer).</summary>
        public async Task<CommonResponse> Send(string message, string? departureDate = null)
        {
            var (controller, _, _) = Harness.Controller(CancellationToken.None);
            var request = OrchestratorHarness.Request(message);
            request.DepartureDate = departureDate;
            return await controller.Prompt(request, CancellationToken.None);
        }
    }
}

using System.Text.Json;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Models.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Spec 0015, end to end through the real ChatController, AgentOrchestrator, ConversationStateManager and
/// package state manager: typed themes, amenities and activities reach the package tool (and the client's
/// own narrowing and party question) as <c>PackageVocabulary</c> entries only.
/// </summary>
public sealed class PackageFilterFlowTests
{
    // ================================================================
    // AC8
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldSendOnlyListValues_WhenTyped()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = ArubaWithDates();
        trip.Next.HotelThemes = "beachfront, waterslide";
        trip.Next.Amenities = "swimming pool";
        trip.Next.Activities = "snorkeling";

        // Act
        // The message itself avoids the typed words: the request log line (not part of this spec) echoes it.
        await trip.Say("Aruba Dec 1 with my usual extras");

        // Assert
        var search = trip.LastSearch();
        Assert.Equal("On the Beach", search.GetProperty("HotelThemes").GetString());
        Assert.Equal("Pool", search.GetProperty("Amenities").GetString());
        Assert.Equal("Snorkeling/Scuba", search.GetProperty("Activities").GetString());

        // One line for the field with a drop - a count only, never the guest's word.
        var dropLine = Assert.Single(trip.Harness.Logs, l => l.Message.StartsWith("Package filter values not in list", StringComparison.Ordinal));
        Assert.Contains("Field=HotelThemes", dropLine.Message, StringComparison.Ordinal);
        Assert.Contains("Dropped=1", dropLine.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(trip.Harness.Logs, l => l.Message.Contains("waterslide", StringComparison.OrdinalIgnoreCase));
    }

    // ================================================================
    // AC9
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldKeepPreviousTheme_WhenNoTypedThemeMatches()
    {
        // Arrange: a searched trip with the Family theme.
        var trip = new Trip();
        trip.Next = ArubaWithDates();
        trip.Next.HotelThemes = "Family";
        await trip.Say("a family trip to Aruba Dec 1");
        Assert.Equal("Family", trip.LastSearch().GetProperty("HotelThemes").GetString());

        // Act: this turn types only a word the list does not know.
        trip.Next = new PackageExtractionResult { HotelThemes = "waterslide" };
        await trip.Say("one with a waterslide");

        // Assert
        Assert.Equal("Family", trip.LastSearch().GetProperty("HotelThemes").GetString());
    }

    // ================================================================
    // AC11
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldSendSameInputs_WhenAlreadyListValues()
    {
        // Arrange: the same request, once typed and once in the list's own spelling.
        var typed = new Trip();
        typed.Next = CancunInMarch("all-inclusive");
        var listed = new Trip();
        listed.Next = CancunInMarch("All-Inclusive");

        // Act
        await typed.Say("7 nights in Cancun in March, all-inclusive");
        await listed.Say("7 nights in Cancun in March, all-inclusive");

        // Assert: the ChatInputs the message asks for, held to the message itself (not only to a baseline
        // that runs the same code) - March, 7 nights, Cancun, no dates, HotelThemes "All-Inclusive".
        var search = typed.LastSearch();
        Assert.Equal("March", search.GetProperty("Month").GetString());
        Assert.Equal("7", search.GetProperty("Nights").GetString());
        Assert.Equal("CUN", search.GetProperty("DestinationCode").GetString());
        Assert.Equal(JsonValueKind.Null, search.GetProperty("DepartureDate").ValueKind);
        Assert.Equal(JsonValueKind.Null, search.GetProperty("ReturnDate").ValueKind);
        Assert.Equal("All-Inclusive", search.GetProperty("HotelThemes").GetString());

        // ...and the typed spelling sends exactly what the list's own spelling does.
        Assert.Equal(listed.Tools.PackageSearches[^1], typed.Tools.PackageSearches[^1]);
    }

    // ================================================================
    // AC13
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldNarrowByMappedAmenity()
    {
        // Arrange: the search returns two packages, one with a Pool.
        var trip = new Trip();
        trip.Tools.PackagesResult = JsonSerializer.Serialize(new[]
        {
            new { hotelCode = "H1", destinationName = "Aruba", hotelThemes = "Family", hotelRating = "4", packagePrice = "1000", hotelAmenities = "Pool, Spa" },
            new { hotelCode = "H2", destinationName = "Aruba", hotelThemes = "Family", hotelRating = "4", packagePrice = "1100", hotelAmenities = "Spa" }
        });
        trip.Next = ArubaWithDates();
        trip.Next.Amenities = "swimming pool";

        // Act
        var data = await trip.Say("Aruba Dec 1 with a swimming pool");

        // Assert: shown narrowed to the one with a Pool, as Narrow does for a list value.
        var package = Assert.Single(data.Packages);
        Assert.Equal("H1", package.HotelCode);
    }

    // ================================================================
    // AC14
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldAskParty_WhenTypedThemeDropped()
    {
        // Arrange: the same request, with and without a theme the list does not know.
        var withTheme = new Trip(askParty: true);
        withTheme.Next = ArubaWithDates();
        withTheme.Next.HotelThemes = "waterslide";
        var withoutTheme = new Trip(askParty: true);
        withoutTheme.Next = ArubaWithDates();

        // Act
        var asked = await withTheme.Say("Aruba Dec 1 with a waterslide");
        var baseline = await withoutTheme.Say("Aruba Dec 1 with a waterslide");

        // Assert: the party question is held in place of the search, the same as with no theme.
        Assert.True(withTheme.State.PackageState!.PartyAsked);
        Assert.NotEmpty(asked.FollowUpQuestion);
        Assert.Equal(baseline.FollowUpQuestion, asked.FollowUpQuestion);
        Assert.Equal(baseline.FollowupOptions.Select(o => o.Question), asked.FollowupOptions.Select(o => o.Question));
        Assert.Empty(withTheme.Tools.PackageSearches);
    }

    // ================================================================
    // AC22 (rev 6)
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldReplaceFamily_WhenAdultsOnlyAsked()
    {
        // Arrange: a searched trip whose Family theme the party owns.
        var trip = new Trip();
        trip.Next = ArubaWithDates();
        trip.Next.HotelThemes = "Family";
        await trip.Say("a family trip to Aruba Dec 1");
        trip.State.PackageState!.Party = Party.Family;
        trip.State.PackageState.PartyTheme = "Family";

        // Act: the model words it "adult only".
        trip.Next = new PackageExtractionResult { HotelThemes = "adult only" };
        await trip.Say("give adults only");

        // Assert: Adults Only replaces Family, and the party no longer owns a theme.
        Assert.Equal("Adults Only", trip.LastSearch().GetProperty("HotelThemes").GetString());
        Assert.Null(trip.State.PackageState!.PartyTheme);

        // And back again: a later "family" replaces Adults Only.
        trip.Next = new PackageExtractionResult { HotelThemes = "family" };
        await trip.Say("actually family friendly");
        Assert.Equal("Family", trip.LastSearch().GetProperty("HotelThemes").GetString());
    }

    // ================================================================
    // SCAFFOLD
    // ================================================================

    private static PackageExtractionResult ArubaWithDates() => new()
    {
        DestinationCode = "AUA",
        DestinationName = "Aruba",
        DepartureDate = "2026-12-01",
        ReturnDate = "2026-12-08"
    };

    private static PackageExtractionResult CancunInMarch(string theme) => new()
    {
        DestinationCode = "CUN",
        DestinationName = "Cancun",
        Month = "March",
        Nights = "7",
        HotelThemes = theme
    };

    /// <summary>A real package flow: real package state manager, scripted extraction, fake package tool.</summary>
    private sealed class Trip
    {
        public Trip(bool askParty = false)
        {
            Tools = FakeMcpToolSource.WithShellyTools();
            Harness = new OrchestratorHarness(
                UserIntent.Package,
                toolSource: Tools,
                packageExtractService: new CountingPackageExtractService(() => Next),
                askParty: askParty);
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

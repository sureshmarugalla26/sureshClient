using System.Text.Json;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Models.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Spec 0015 rev 8, end to end through the real controller and package state manager: a changed
/// preference replaces the old one whole - a typed month replaces exact dates (and the reverse), and a
/// cued single price bound replaces the whole range.
/// </summary>
public sealed class PreferenceChangeFlowTests
{
    // ================================================================
    // AC23
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldReplaceExactDates_WhenMonthTyped()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = new PackageExtractionResult { DestinationCode = "AUA", DestinationName = "Aruba", DepartureDate = "2026-12-20", Nights = "7" };
        await trip.Say("Aruba Dec 20 for 7 nights");
        Assert.Equal("2026-12-20", trip.LastSearch().GetProperty("DepartureDate").GetString());

        // Act
        trip.Next = new PackageExtractionResult { Month = "March" };
        await trip.Say("make it March");

        // Assert
        var search = trip.LastSearch();
        Assert.Equal("March", search.GetProperty("Month").GetString());
        Assert.Equal(JsonValueKind.Null, search.GetProperty("DepartureDate").ValueKind);
        Assert.Equal(JsonValueKind.Null, search.GetProperty("ReturnDate").ValueKind);
        Assert.Equal("7", search.GetProperty("Nights").GetString());
    }

    // ================================================================
    // AC24
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldReplaceMonth_WhenDateTyped()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = new PackageExtractionResult { DestinationCode = "AUA", DestinationName = "Aruba", Month = "March", Nights = "7" };
        await trip.Say("Aruba in March for 7 nights");

        // Act
        trip.Next = new PackageExtractionResult { DepartureDate = "2026-12-20" };
        await trip.Say("leave Dec 20");

        // Assert
        var search = trip.LastSearch();
        Assert.Equal("2026-12-20", search.GetProperty("DepartureDate").GetString());
        Assert.Equal(JsonValueKind.Null, search.GetProperty("Month").ValueKind);
    }

    // ================================================================
    // AC25
    // ================================================================

    [Theory]
    [InlineData("under $1500", null, "1500", null, "1500")]
    [InlineData("over $1200", "1200", null, "1200", null)]
    [InlineData("change the minimum to $1200", "1200", null, "1200", "2000")]
    public async Task PromptRoute_ShouldReplaceWholePriceRange_WhenOneBoundCued(
        string message, string? min, string? max, string? expectedMin, string? expectedMax)
    {
        // Arrange: a searched trip priced $1000 to $2000.
        var trip = new Trip();
        trip.Next = new PackageExtractionResult { DestinationCode = "AUA", DestinationName = "Aruba", Month = "March", Nights = "7", MinPrice = "1000", MaximumPrice = "2000" };
        await trip.Say("Aruba in March 7 nights $1000 to $2000");

        // Act
        trip.Next = new PackageExtractionResult { MinPrice = min, MaximumPrice = max };
        await trip.Say(message);

        // Assert
        var search = trip.LastSearch();
        Assert.Equal(expectedMin, search.GetProperty("MinPrice").GetString());
        Assert.Equal(expectedMax, search.GetProperty("MaxPrice").GetString());
    }

    // ================================================================
    // SCAFFOLD
    // ================================================================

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

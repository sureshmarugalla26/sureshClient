using System.Text;
using System.Text.Json;
using ALG.AI.Agentic.Tests.FollowUp;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Models.Chat;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.Services.Origin;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;
using Microsoft.Extensions.Logging;

namespace ALG.AI.Agentic.Tests.Origin;

/// <summary>
/// Spec 0014, end to end through the real ChatController, AgentOrchestrator and ConversationStateManager:
/// a guest changes the one departure origin from the chat, keeps the trip, and every reply carries the
/// session origin as selectedOrg.
/// </summary>
public sealed class OriginChangeFlowTests
{
    private const string BeachQuestion = "Tell me a little about the kind of beach vacation you're in the mood for.";
    private const string NightsQuestion = "How many nights would you like to stay?";
    private const string NotOffered = "Sorry, we don't offer departures from that airport yet. You're still flying from New York - JFK (JFK).";
    private static readonly string[] BeachOptions = ["A relaxing escape", "A family adventure", "An adults-only", "Something different"];
    private static readonly string[] NightsOptions = ["3 nights", "5 nights", "7 nights"];

    // ================================================================
    // AC1 / AC14: selectedOrg on every orchestrator reply, never on a blocked one
    // ================================================================

    [Theory]
    [InlineData(UserIntent.Greeting, ServiceTopic.None, "hi")]
    [InlineData(UserIntent.OutOfScope, ServiceTopic.None, "who is the president")]
    [InlineData(UserIntent.General, ServiceTopic.Cruises, "do you do cruises")]
    [InlineData(UserIntent.Package, ServiceTopic.None, "Cancun please")]
    public async Task PromptRoute_ShouldReturnSelectedOrg_ForEachReplyKind(UserIntent intent, ServiceTopic topic, string message)
    {
        // Arrange: Package with the default (not ready) state is the package early return.
        var harness = new OrchestratorHarness(intent, topic: topic, origins: TestOrigins.Settings());

        // Act
        var (status, data) = await Prompt(harness, message);

        // Assert
        Assert.Equal(200, status);
        Assert.Equal("JFK", data.SelectedOrg);
    }

    [Fact]
    public async Task PromptRoute_ShouldReturnSelectedOrg_WhenGeneralAnswer()
    {
        // Arrange: call D answers.
        var harness = new OrchestratorHarness(
            UserIntent.General,
            OrchestratorHarness.AnswerScript("{\"answer\":\"Yes, it is sunny.\"}"),
            origins: TestOrigins.Settings());

        // Act
        var (status, data) = await Prompt(harness, "is it sunny there");

        // Assert
        Assert.Equal(200, status);
        Assert.Equal("Yes, it is sunny.", data.Assistant);
        Assert.Equal("JFK", data.SelectedOrg);
    }

    [Fact]
    public async Task StreamRoute_ShouldSendSelectedOrgInDone_WhenReplied()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.General, origins: TestOrigins.Settings());

        // Act
        var frames = await Stream(harness, "change origin to MLI");

        // Assert
        var done = Assert.Single(frames, f => f.Name == "done");
        Assert.Equal("MLI", done.Data.GetProperty("selectedOrg").GetString());
    }

    [Fact]
    public async Task PromptRoute_ShouldOmitSelectedOrg_WhenBlocked()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.General, origins: TestOrigins.Settings());

        // Act
        var (_, data) = await Prompt(harness, "my ssn is 123-45-6789");

        // Assert
        Assert.Null(data.SelectedOrg);
        Assert.False(JsonSerializer.SerializeToElement(data, RecordingChatEventSink.SerializerOptions).TryGetProperty("selectedOrg", out _));
    }

    [Fact]
    public async Task StreamRoute_ShouldOmitSelectedOrg_WhenBlocked()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.General, origins: TestOrigins.Settings());

        // Act
        var frames = await Stream(harness, "my ssn is 123-45-6789");

        // Assert
        var done = Assert.Single(frames, f => f.Name == "done");
        Assert.False(done.Data.TryGetProperty("selectedOrg", out _));
    }

    // ================================================================
    // AC2 / AC3 / AC7: no trip
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldConfirmAndShowFirstVisit_WhenNoTrip()
    {
        // Arrange: a classifier that says Resort would route elsewhere - an origin change never asks it.
        var harness = new OrchestratorHarness(UserIntent.Resort, origins: TestOrigins.Settings());

        // Act
        var (_, data) = await Prompt(harness, "change origin to MLI");

        // Assert
        Assert.Equal("You're all set! You're now flying from Moline (MLI).", data.Assistant);
        Assert.Equal(BeachQuestion, data.FollowUpQuestion);
        Assert.Equal(BeachOptions, data.FollowupOptions.Select(o => o.Question));
        Assert.Equal("MLI", data.SelectedOrg);
        Assert.Equal(UserIntent.OriginChange, harness.Memory.Get(OrchestratorHarness.SessionId)!.Intent);
        Assert.Equal(0, harness.Inner.ResponseCalls + harness.Inner.StreamingCalls);
        Assert.Equal(0, harness.PackageBuildCalls);
    }

    [Theory]
    [InlineData("fly from Atlanta", "ATL")]
    [InlineData("Actually, I'm flying out of Newark please", "EWR")]
    [InlineData("switch my departure airport to bos", "BOS")]
    [InlineData("fly from St Louis", "STL")]
    [InlineData("change origin to LaGuardia", "LGA")]
    [InlineData("fly from Dallas", "DFW")]
    [InlineData("change origin to Atlnta", "ATL")]
    [InlineData("fly from Honolulu", "HNL")]
    [InlineData("change origin to ATL", "ATL")]
    public async Task PromptRoute_ShouldSetOrigin_WhenCuePhraseVariant(string message, string expected)
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.General, origins: TestOrigins.Settings());

        // Act
        var (_, data) = await Prompt(harness, message);

        // Assert: one airport fits, so it is set without a question.
        Assert.Equal(expected, data.SelectedOrg);
        Assert.StartsWith("You're all set! You're now flying from ", data.Assistant, StringComparison.Ordinal);
        Assert.Equal(BeachQuestion, data.FollowUpQuestion);
    }

    [Theory]
    [InlineData("change origin to Hawaii", "Hawaii-Hilo-Island of Hawaii (ITO)", "Hawaii-Honolulu-Oahu (HNL)", "HNL")]
    [InlineData("fly from New York", "New York - JFK (JFK)", "New York - La Guardia (LGA)", "LGA")]
    [InlineData("fly from Chicago", "Chicago - Midway (MDW)", "Chicago - O'Hare (ORD)", "ORD")]
    [InlineData("fly from Houston", "Houston - Hobby (HOU)", "Houston - Intercontinental (IAH)", "IAH")]
    public async Task PromptRoute_ShouldAskWhichAirport_ThenSetThePickedOne(string message, string anOption, string picked, string expected)
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.General, origins: TestOrigins.Settings());

        // Act
        var (_, asked) = await Prompt(harness, message);
        var (_, set) = await Prompt(harness, picked);

        // Assert: asked, nothing changed yet; then the picked airport is set.
        Assert.Equal(OriginChangeRequest.ChoiceQuestion, asked.FollowUpQuestion);
        Assert.Contains(anOption, asked.FollowupOptions.Select(o => o.Question));
        Assert.Contains(picked, asked.FollowupOptions.Select(o => o.Question));
        Assert.Equal("JFK", asked.SelectedOrg);
        Assert.Equal(expected, set.SelectedOrg);
        Assert.StartsWith("You're all set! You're now flying from ", set.Assistant, StringComparison.Ordinal);
        Assert.NotEqual(OriginChangeRequest.ChoiceQuestion, set.FollowUpQuestion);
    }

    [Fact]
    public async Task PromptRoute_ShouldSetTheTypedAirport_WhenWhichAirportWasAsked()
    {
        var harness = new OrchestratorHarness(UserIntent.General, origins: TestOrigins.Settings());

        await Prompt(harness, "fly from Hawaii");
        var (_, data) = await Prompt(harness, "Maui");

        Assert.Equal("OGG", data.SelectedOrg);
        Assert.Equal("You're all set! You're now flying from Hawaii-Maui (OGG).", data.Assistant);
    }

    // ================================================================
    // AC6 / AC16: not offered, and the Canada split
    // ================================================================

    [Theory]
    [InlineData("fly from Albany", "Albany")]
    [InlineData("fly from Toronto", "Toronto")]
    public async Task PromptRoute_ShouldKeepOrigin_WhenAirportNotOffered(string message, string city)
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.General, origins: TestOrigins.Settings());

        // Act
        var (_, data) = await Prompt(harness, message);

        // Assert: fixed copy, never the guest's words; "fly from Toronto" is not the Canada reply.
        Assert.Equal(NotOffered, data.Assistant);
        Assert.DoesNotContain(city, data.Assistant, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("JFK", data.SelectedOrg);
        Assert.Equal(UserIntent.OriginChange, harness.Memory.Get(OrchestratorHarness.SessionId)!.Intent);
    }

    [Fact]
    public async Task PromptRoute_ShouldKeepCanadaReply_WhenTripRequestFromToronto()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Package, origins: TestOrigins.Settings());

        // Act
        var (_, data) = await Prompt(harness, "Cancun from Toronto in March");

        // Assert
        Assert.StartsWith(ServiceRedirectsTests.CanadaPackages, data.Assistant, StringComparison.Ordinal);
        Assert.Equal("JFK", data.SelectedOrg);
    }

    // ================================================================
    // AC4 / AC10: a searched, ready trip is searched again from the new origin
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldSearchAgainFromNewOrigin_WhenTripSearchedAndReady()
    {
        // Arrange: a real package flow searched Antigua from JFK.
        var trip = new Trip();
        trip.Next = AntiguaFullDates();
        await trip.Say("7 nights in Antigua Jan 15");
        Assert.True(trip.State.PackageState is { PackageSearched: true, ReadyForMcp: true });
        var searches = trip.Tools.PackageSearches.Count;
        var extractions = trip.Extract.ExtractCalls;

        // Act
        var data = await trip.Say("change origin to MLI");

        // Assert: one search, from MLI, with the same destination and dates; nothing read from the message.
        Assert.Equal(searches + 1, trip.Tools.PackageSearches.Count);
        var search = JsonDocument.Parse(trip.Tools.PackageSearches[^1]).RootElement;
        Assert.Equal("MLI", search.GetProperty("Origin").GetString());
        Assert.Equal("ANU", search.GetProperty("DestinationCode").GetString());
        Assert.Equal("2027-01-15", search.GetProperty("DepartureDate").GetString());
        Assert.Equal(extractions, trip.Extract.ExtractCalls);
        Assert.Equal("MLI", data.SelectedOrg);
        Assert.Equal(UserIntent.Package, trip.State.Intent);
    }

    [Fact]
    public async Task PromptRoute_ShouldSearchFromChangedOrigin_WhenEarlierTripNamedAnother()
    {
        // Arrange: the trip request named Boston, so the first search ran from BOS.
        var trip = new Trip();
        trip.Next = AntiguaFullDates(originName: "Boston");
        var first = await trip.Say("7 nights in Antigua Jan 15 from Boston");
        Assert.Equal("BOS", first.SelectedOrg);
        await trip.Say("fly from Atlanta");

        // Act: a later package turn that names no origin ("Boston" is still in the merged context).
        trip.Next = new PackageExtractionResult();
        var data = await trip.Say("show me those again");

        // Assert
        var search = JsonDocument.Parse(trip.Tools.PackageSearches[^1]).RootElement;
        Assert.Equal("ATL", search.GetProperty("Origin").GetString());
        Assert.Equal("ATL", data.SelectedOrg);
    }

    // ================================================================
    // A searched trip searched again names what changed - and only then
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldOpenWithOriginNote_WhenSearchedTripOriginChanges()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = AntiguaFullDates();
        var first = await trip.Say("7 nights in Antigua Jan 15");

        // Act
        var data = await trip.Say("Chanhe origin to Moline");

        // Assert: the first search is not a change; the re-search says so first.
        Assert.DoesNotContain("is now", first.Assistant, StringComparison.Ordinal);
        Assert.StartsWith("Your origin is now Moline (MLI). ", data.Assistant, StringComparison.Ordinal);
        Assert.Equal("MLI", data.SelectedOrg);
    }

    [Fact]
    public async Task PromptRoute_ShouldOpenWithDestinationNote_WhenSearchedTripDestinationChanges()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = AntiguaFullDates();
        await trip.Say("7 nights in Antigua Jan 15");

        // Act
        trip.Next = new PackageExtractionResult { DestinationCode = "AUA", DestinationName = "Aruba" };
        var data = await trip.Say("make it Aruba");

        // Assert
        Assert.StartsWith("Your destination is now Aruba. ", data.Assistant, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PromptRoute_ShouldNotAddNote_WhenSearchedTripRefinedWithoutChange()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = AntiguaFullDates();
        await trip.Say("7 nights in Antigua Jan 15");

        // Act: the same trip again, nothing changed.
        trip.Next = new PackageExtractionResult();
        var data = await trip.Say("show me those again");

        // Assert
        Assert.DoesNotContain("is now", data.Assistant, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PromptRoute_ShouldPreferOriginName_WhenExtractedCodeDisagrees()
    {
        // Arrange: the model read "from Atlanta" but picked the wrong code.
        var trip = new Trip();
        trip.Next = AntiguaFullDates(originName: "Atlanta");
        trip.Next.OriginCode = "BOS";

        // Act
        var data = await trip.Say("7 nights in Antigua Jan 15 from Atlanta");

        // Assert
        Assert.Equal("ATL", data.SelectedOrg);
    }

    [Fact]
    public async Task PromptRoute_ShouldKeepOrigin_WhenExtractedNameNotListedButCodeIs()
    {
        // Arrange: a name not offered must not fall back to the model's code pick.
        var trip = new Trip();
        trip.Next = AntiguaFullDates(originName: "Albany");
        trip.Next.OriginCode = "BOS";

        // Act
        var data = await trip.Say("7 nights in Antigua Jan 15 from Albany");

        // Assert
        Assert.Equal("JFK", data.SelectedOrg);
    }

    // ================================================================
    // AC5: the package flow is active with a question pending
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldConfirmAndKeepPendingQuestion_WhenFlowActive()
    {
        // Arrange
        var memory = Seed(NightsPending());
        var harness = new OrchestratorHarness(UserIntent.General, memory: memory, origins: TestOrigins.Settings());

        // Act
        var (_, data) = await Prompt(harness, "fly from Atlanta");

        // Assert: the confirmation, the same question and options, no search.
        Assert.Equal("You're all set! You're now flying from Atlanta (ATL).", data.Assistant);
        Assert.Equal(NightsQuestion, data.FollowUpQuestion);
        Assert.Equal(NightsOptions, data.FollowupOptions.Select(o => o.Question));
        Assert.Equal(0, harness.ToolSource.ToolInvocations);
        Assert.Equal(0, harness.PackageBuildCalls);
        Assert.True(memory.Get(OrchestratorHarness.SessionId)!.ResumesPackage);

        // And the answer to the pending question is still the package flow, from the new origin.
        await Prompt(harness, "7 nights");
        Assert.Equal(UserIntent.Package, memory.Get(OrchestratorHarness.SessionId)!.Intent);
        Assert.Equal("ATL", harness.PackageBuildOrigin);
    }

    // ================================================================
    // AC8: the request origin and the chat origin
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldKeepChatOrigin_UntilRequestOriginChanges()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting, origins: TestOrigins.Settings());
        await Prompt(harness, "change origin to MLI");

        // Act / Assert: the UI hasn't synced and still sends JFK - the chat change stands.
        Assert.Equal("MLI", (await Prompt(harness, "hi")).Data.SelectedOrg);

        // The UI changed the origin to ATL - that wins.
        Assert.Equal("ATL", (await Prompt(harness, "hi", origin: "ATL")).Data.SelectedOrg);
    }

    [Theory]
    [InlineData("XYZ", "XYZ")]
    [InlineData("Atlanta", "JFK")]
    public async Task PromptRoute_ShouldTrustThreeLetterCodes_WhenFirstRequest(string origin, string expected)
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting, origins: TestOrigins.Settings());

        // Act
        var (_, data) = await Prompt(harness, "hi", origin);

        // Assert
        Assert.Equal(expected, data.SelectedOrg);
    }

    // ================================================================
    // AC9: an origin named in a trip request
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldUseResolvedOrigin_WhenNamedInTripRequest()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = AntiguaFullDates(originName: "Atlanta");

        // Act
        var data = await trip.Say("7 nights in Antigua Jan 15 from Atlanta");

        // Assert
        Assert.Equal("ATL", data.SelectedOrg);
        Assert.Equal("ATL", JsonDocument.Parse(trip.Tools.PackageSearches[^1]).RootElement.GetProperty("Origin").GetString());
        Assert.Equal("Atlanta", trip.State.PackageState!.Origin);
    }

    [Fact]
    public async Task PromptRoute_ShouldKeepOrigin_WhenTripRequestOriginNotListed()
    {
        // Arrange
        var trip = new Trip();
        trip.Next = AntiguaFullDates(originName: "Albany");

        // Act
        var data = await trip.Say("7 nights in Antigua Jan 15 from Albany");

        // Assert: the previous origin, its catalogue name, and a log line with no guest text.
        Assert.Equal("JFK", data.SelectedOrg);
        Assert.Equal("JFK", JsonDocument.Parse(trip.Tools.PackageSearches[^1]).RootElement.GetProperty("Origin").GetString());
        Assert.Equal("New York - JFK", trip.State.PackageState!.Origin);
        var warning = Assert.Single(trip.Harness.Logs, l => l.Message.StartsWith("Origin from trip request not applied", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.DoesNotContain("Albany", warning.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ================================================================
    // AC12 / AC17: switched off, and routing around an origin reply
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldRouteAsToday_WhenOriginsDisabled()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting, origins: TestOrigins.Settings(enabled: false));

        // Act
        var (_, data) = await Prompt(harness, "change origin to MLI");

        // Assert
        Assert.Equal(UserIntent.Greeting, harness.Memory.Get(OrchestratorHarness.SessionId)!.Intent);
        Assert.Equal("JFK", data.SelectedOrg);
    }

    [Fact]
    public async Task PromptRoute_ShouldForcePackage_WhenSomethingDifferentAfterOriginReply()
    {
        // Arrange: the no-trip origin reply shows the first-visit chips.
        var harness = new OrchestratorHarness(UserIntent.General, origins: TestOrigins.Settings());
        await Prompt(harness, "change origin to MLI");

        // Act
        await Prompt(harness, "Something different");

        // Assert
        Assert.Equal(UserIntent.Package, harness.Memory.Get(OrchestratorHarness.SessionId)!.Intent);
        Assert.Equal(1, harness.PackageBuildCalls);
        Assert.Equal("MLI", harness.PackageBuildOrigin);
    }

    // ================================================================
    // SCAFFOLD
    // ================================================================

    /// <summary>A real package flow: real package state manager, scripted extraction, fake package tool.</summary>
    private sealed class Trip
    {
        public Trip()
        {
            Extract = new CountingPackageExtractService(() => Next);
            Tools = FakeMcpToolSource.WithShellyTools();
            Harness = new OrchestratorHarness(
                UserIntent.Package,
                toolSource: Tools,
                packageExtractService: Extract,
                origins: TestOrigins.Settings());
        }

        public PackageExtractionResult Next { get; set; } = new();

        public CountingPackageExtractService Extract { get; }

        public FakeMcpToolSource Tools { get; }

        public OrchestratorHarness Harness { get; }

        public ConversationState State => Harness.Memory.Get(OrchestratorHarness.SessionId)!;

        public async Task<ChatResponseData> Say(string message) => (await Prompt(Harness, message)).Data;
    }

    private static PackageExtractionResult AntiguaFullDates(string? originName = null) => new()
    {
        DestinationCode = "ANU",
        DestinationName = "Antigua",
        DepartureDate = "2027-01-15",
        ReturnDate = "2027-01-22",
        OriginName = originName
    };

    private static ConversationState NightsPending() => new()
    {
        Intent = UserIntent.Package,
        PackageState = new PackageConversationState
        {
            Destination = "Cancun",
            DestinationCode = "CUN",
            Month = "March",
            ReadyForMcp = false,
            MissingArguments = ["Nights"]
        },
        FollowUpQuestion = NightsQuestion,
        FollowupOptions = NightsOptions.Select(o => new FollowupOptions { Question = o }).ToList()
    };

    private static ConversationStateMemory Seed(ConversationState state)
    {
        var memory = OrchestratorHarness.NewMemory();
        state.SessionId = OrchestratorHarness.SessionId;
        memory.Save(OrchestratorHarness.SessionId, state);
        return memory;
    }

    private static async Task<(int Status, ChatResponseData Data)> Prompt(OrchestratorHarness harness, string message, string origin = OrchestratorHarness.Origin)
    {
        var (controller, _, _) = harness.Controller(CancellationToken.None);
        var request = OrchestratorHarness.Request(message);
        request.Origin = origin;
        var result = await controller.Prompt(request, CancellationToken.None);
        return (result.Status, Assert.IsType<ChatResponseData>(result.Data));
    }

    private static async Task<List<Frame>> Stream(OrchestratorHarness harness, string message)
    {
        var (controller, _, body) = harness.Controller(CancellationToken.None);
        await controller.Stream(OrchestratorHarness.Request(message));
        return Encoding.UTF8.GetString(body.ToArray())
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Where(raw => !raw.StartsWith(':'))
            .Select(raw =>
            {
                var lines = raw.Split('\n');
                return new Frame(lines[0]["event: ".Length..], JsonDocument.Parse(lines[1]["data: ".Length..]).RootElement.Clone());
            })
            .ToList();
    }

    private sealed record Frame(string Name, JsonElement Data);
}

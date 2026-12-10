using System.Text.Json;
using ALG.AI.Agentic.Tests.Advisor;
using ALG.AI.Agentic.Tests.FollowUp;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Interfaces;
using MCPClient.API.Services.Advisor;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// Spec 0007 AC25: on a results turn the advice is written after the search is done and the answer
/// has started, is sent as the one delta, and the cards follow - the step rules of spec 0002 kept.
/// </summary>
public sealed class PackageAdvisorStreamTests
{
    private const string Prompt = "Cancun in December with the kids";
    private const string Advice = "For a family, Riu Cancun at $812 has a kids' club and plenty to do.";

    private static readonly string Found = JsonSerializer.Serialize(Enumerable.Range(0, 3).Select(i => new
    {
        hotelCode = $"H{i}",
        hotelName = $"Resort {i}",
        destinationName = "Cancun",
        hotelThemes = "Family, All-Inclusive",
        packagePrice = (812 + i * 100).ToString()
    }));

    private sealed class SnapshotAdvisor : IPackageAdvisor
    {
        private readonly Func<List<string>> _snapshot;

        public SnapshotAdvisor(Func<List<string>> snapshot)
        {
            _snapshot = snapshot;
        }

        public List<string>? EventsWhenAsked { get; private set; }

        public bool? HasSentDeltaWhenAsked { get; set; }

        public Func<bool>? HasSentDelta { get; set; }

        public Task<string?> AdviseAsync(AdvisorInput input, CancellationToken cancellationToken = default)
        {
            EventsWhenAsked = _snapshot();
            HasSentDeltaWhenAsked = HasSentDelta?.Invoke();
            return Task.FromResult<string?>(Advice);
        }
    }

    private static OrchestratorHarness Harness(IPackageAdvisor advisor)
    {
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.PackagesResult = Found;

        return new OrchestratorHarness(
            UserIntent.Package,
            toolSource: tools,
            packageExtractService: new CountingPackageExtractService(() => new PackageExtractionResult
            {
                DestinationCode = "CUN",
                DestinationName = "Cancun",
                Month = "December"
            }),
            partyReader: new FakeTripPartyReader { Fixed = new TripPartyRead(Party.Family, null, null) },
            advisor: advisor,
            advisorEnabled: true);
    }

    [Fact]
    public async Task HandleAsync_ShouldCompleteSearchThenStartAnswerThenAdvise_ThenSendAdviceAndCards()
    {
        // Arrange
        RecordingChatEventSink? sink = null;
        var advisor = new SnapshotAdvisor(() => PackageAdvisorTests.Labels(sink!));
        sink = new RecordingChatEventSink();
        advisor.HasSentDelta = () => sink.HasSentDelta;
        var harness = Harness(advisor);

        // Act
        var response = await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert: when the advisor was asked, the search was done and the answer running, with no text sent yet.
        var before = advisor.EventsWhenAsked!;
        Assert.Contains("step:search:done", before);
        Assert.Contains("status:answering", before);
        Assert.Contains("step:answer:running", before);
        Assert.DoesNotContain("delta", before);
        Assert.False(advisor.HasSentDeltaWhenAsked);
        Assert.True(before.IndexOf("step:search:done") < before.IndexOf("status:answering"));
        Assert.True(before.IndexOf("status:answering") < before.IndexOf("step:answer:running"));

        // The turn: exactly one status answering, then the advice as the one delta, then the cards.
        var labels = PackageAdvisorTests.Labels(sink);
        Assert.Equal(1, labels.Count(l => l == "status:answering"));
        Assert.Equal(Advice, sink.Deltas.Single());
        Assert.True(sink.HasSentDelta);
        Assert.Equal(Advice, response.Data.Assistant);
        Assert.True(labels.IndexOf("delta") < labels.IndexOf("packages"));
        Assert.True(labels.IndexOf("step:search:done") < labels.IndexOf("status:answering"));
        Assert.True(labels.IndexOf("step:answer:running") < labels.IndexOf("delta"));
        Assert.True(labels.IndexOf("packages") < labels.IndexOf("step:answer:done"));
        Assert.Equal("done", labels[^1]);
        Assert.Equal(1, labels.Count(l => l == "step:search:done"));

        // The search step carries its count and what was shown.
        var searchDone = sink.StepFrames.Single(e => e.StepId == "search" && e.StepState == "done");
        Assert.Equal(3, searchDone.StepDetail.GetProperty("count").GetInt32());
        Assert.Equal(3, searchDone.StepDetail.GetProperty("shown").GetInt32());
    }

    [Fact]
    public async Task HandleAsync_ShouldCarryTheSameAssistant_OnChatAndStream()
    {
        // Arrange
        var chatHarness = Harness(new SnapshotAdvisor(() => []));
        var streamHarness = Harness(new SnapshotAdvisor(() => []));
        var sink = new RecordingChatEventSink();

        // Act
        var chat = await chatHarness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), CancellationToken.None);
        await streamHarness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert
        Assert.Equal(Advice, chat.Data.Assistant);
        Assert.Equal(Advice, sink.Deltas.Single());
        Assert.Equal(Advice, sink.Events[^1].Payload.GetProperty("assistant").GetString());
    }

    [Fact]
    public async Task AnswerStartingAsync_ShouldSendTheAnswerPairOnce_WithoutSettingHasSentDelta()
    {
        // Arrange
        var sink = new RecordingChatEventSink();

        // Act
        await sink.AnswerStartingAsync(CancellationToken.None);
        await sink.AnswerStartingAsync(CancellationToken.None);
        var sentAfterStart = sink.HasSentDelta;
        await sink.DeltaAsync("text", CancellationToken.None);

        // Assert
        Assert.False(sentAfterStart);
        Assert.True(sink.HasSentDelta);
        Assert.Equal(new[] { "status:answering", "step:answer:running", "delta" }, PackageAdvisorTests.Labels(sink));
    }

    [Fact]
    public async Task DeltaAsync_ShouldStillSendTheAnswerPairBeforeTheFirstDelta_WhenAnswerStartingWasNotCalled()
    {
        // Arrange
        var sink = new RecordingChatEventSink();

        // Act
        await sink.DeltaAsync("one", CancellationToken.None);
        await sink.DeltaAsync("two", CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "status:answering", "step:answer:running", "delta", "delta" }, PackageAdvisorTests.Labels(sink));
    }

    [Fact]
    public async Task AnswerStartingAsync_ShouldBeForwardedByTheCountingSink()
    {
        // Arrange
        var inner = new RecordingChatEventSink();
        var counting = new CountingStepSink(inner);

        // Act
        await counting.AnswerStartingAsync(CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "status:answering", "step:answer:running" }, PackageAdvisorTests.Labels(inner));
    }
}

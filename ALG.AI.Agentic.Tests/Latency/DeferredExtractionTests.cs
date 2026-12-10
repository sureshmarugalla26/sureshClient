using System.Text;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Services;
using Microsoft.Extensions.Logging;

namespace ALG.AI.Agentic.Tests.Latency;

/// <summary>
/// Spec 0003 C3: Resort / RestaurantMenu extraction runs concurrently with call D and is awaited
/// before the response (AC11); its failure and the protected region's failures (AC12).
/// </summary>
public sealed class DeferredExtractionTests
{
    private const string SessionId = OrchestratorHarness.SessionId;
    private const string Prompt = "What pools does the Grand Oasis have?";
    private const string WarningLine = "Deferred extraction failed after the turn failed.";
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan NegativeWait = TimeSpan.FromMilliseconds(250);

    // ---------------------------------------------------------------- AC11

    [Fact]
    public async Task BuildStateAsync_ShouldReturnBeforeResortExtraction_WhenDeferred()
    {
        // Arrange
        var resort = new GatedResortStateManager();
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Resort),
            new CountingPackageExtractService(CountingPackageExtractService.Ready),
            StateManagerFactory.Latency(defer: true),
            resort);

        // Act
        var build = await factory.StateManager.BuildStateAsync(SessionId, Prompt, StateManagerFactory.Origin, new NullChatEventSink());

        // Assert: returned while the resort fake is still gated.
        Assert.True(build.IsDeferred);
        Assert.False(resort.Completion.Task.IsCompleted);
        Assert.False(build.DeferredExtraction.IsCompleted);
        Assert.Null(build.State.ResortState);

        var result = new ResortConversationState { SessionId = SessionId, HotelName = "Grand Oasis" };
        resort.Completion.SetResult(result);
        await build.DeferredExtraction.WaitAsync(TestTimeout);
        Assert.Same(result, build.State.ResortState);
        Assert.Same(build.State, factory.Memory.Get(SessionId));
    }

    [Fact]
    public async Task BuildStateAsync_ShouldWaitForResortExtraction_WhenDeferralOff()
    {
        // Arrange
        var resort = new GatedResortStateManager();
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Resort),
            new CountingPackageExtractService(CountingPackageExtractService.Ready),
            StateManagerFactory.Latency(defer: false),
            resort);

        // Act
        var pending = factory.StateManager.BuildStateAsync(SessionId, Prompt, StateManagerFactory.Origin, new NullChatEventSink());
        await Eventually.TrueAsync(() => resort.Calls == 1, "the resort extraction to start");
        var completedBeforeGate = pending.IsCompleted;
        var result = new ResortConversationState { SessionId = SessionId, HotelName = "Grand Oasis" };
        resort.Completion.SetResult(result);
        var build = await pending.WaitAsync(TestTimeout);

        // Assert
        Assert.False(completedBeforeGate);
        Assert.False(build.IsDeferred);
        Assert.Same(Task.CompletedTask, build.DeferredExtraction);
        Assert.Same(result, build.State.ResortState);
    }

    [Theory]
    [InlineData(UserIntent.General)]
    [InlineData(UserIntent.Greeting)]
    [InlineData(UserIntent.OutOfScope)]
    [InlineData(UserIntent.Package)]
    [InlineData(UserIntent.PowerReview)]
    [InlineData(UserIntent.ServiceRequest)]
    public async Task BuildStateAsync_ShouldNotDefer_OtherIntents(UserIntent intent)
    {
        // Arrange
        var factory = new StateManagerFactory(
            new GatedIntentService(intent),
            new CountingPackageExtractService(CountingPackageExtractService.Ready),
            StateManagerFactory.Latency(speculate: true, defer: true, skipFollowUp: true));

        // Act
        var build = await factory.StateManager.BuildStateAsync(SessionId, Prompt, StateManagerFactory.Origin, new NullChatEventSink());

        // Assert
        Assert.False(build.IsDeferred);
        Assert.Same(Task.CompletedTask, build.DeferredExtraction);
    }

    [Fact]
    public async Task HandleAsync_ShouldAwaitDeferredResortExtraction_AndKeepOneStateObject()
    {
        // Arrange: a NEW session, the REAL resort state manager over a gated extractor.
        var extractor = new GatedResortExtractService();
        var harness = DeferringHarness(UserIntent.Resort, out var callDDone, extractor: extractor);
        var sink = new RecordingChatEventSink(onWrite: e => SignalWhenAnswered(e, callDDone));

        // Act
        var turn = harness.Orchestrator.HandleAsync(SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);
        await callDDone.Task.WaitAsync(TestTimeout);
        var completedBeforeGate = await Task.WhenAny(turn, Task.Delay(NegativeWait)) == turn;
        extractor.Gate.SetResult(new ResortExtractionResult { HotelCode = "71302", HotelName = "Grand Oasis" });
        await turn.WaitAsync(TestTimeout);

        // Assert: HandleAsync waited for the extraction.
        Assert.False(completedBeforeGate);

        // One ConversationState in the cache carries the intent, the late state and both messages.
        var state = harness.Memory.Get(SessionId)!;
        Assert.Equal(UserIntent.Resort, state.Intent);
        Assert.Equal("Grand Oasis", state.ResortState!.HotelName);
        Assert.Equal("71302", state.ResortState.HotelCode);
        Assert.Equal(2, state.Messages.Count);
        Assert.Equal(1, harness.SavedLines);

        // The 0001 status sequence is unchanged.
        AssertStatusSequence(sink);
    }

    [Fact]
    public async Task HandleAsync_ShouldAwaitDeferredMenuExtraction_AndKeepOneStateObject()
    {
        // Arrange
        var extractor = new GatedMenuExtractService();
        var harness = DeferringHarness(UserIntent.RestaurantMenu, out var callDDone, menuExtractor: extractor);
        var sink = new RecordingChatEventSink(onWrite: e => SignalWhenAnswered(e, callDDone));

        // Act
        var turn = harness.Orchestrator.HandleAsync(SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);
        await callDDone.Task.WaitAsync(TestTimeout);
        var completedBeforeGate = await Task.WhenAny(turn, Task.Delay(NegativeWait)) == turn;
        extractor.Gate.SetResult(new RestaurantMenuExtractionResult { HotelCode = "71302" });
        await turn.WaitAsync(TestTimeout);

        // Assert
        Assert.False(completedBeforeGate);
        var state = harness.Memory.Get(SessionId)!;
        Assert.Equal(UserIntent.RestaurantMenu, state.Intent);
        Assert.Equal("71302", state.RestaurantMenuState!.HotelCode);
        Assert.Equal(2, state.Messages.Count);
        AssertStatusSequence(sink);
    }

    // ---------------------------------------------------------------- AC12

    [Fact]
    public async Task HandleAsync_ShouldThrow_WhenDeferredExtractionFailsAfterCallD()
    {
        // Arrange (chatOld): the extraction fails while call D is answering successfully.
        var extractor = new GatedResortExtractService();
        var failure = new HttpRequestException("extractor failed");
        var harness = ResortHarness(
            extractor,
            OrchestratorHarness.AnswerScript("{\"answer\":\"Pools galore.\"}"),
            beforeStreamedUpdate: (_, _) => extractor.Gate.TrySetException(failure));

        // Act
        var exception = await Record.ExceptionAsync(() =>
            harness.Orchestrator.HandleAsync(SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), CancellationToken.None));

        // Assert
        Assert.Same(failure, exception);
        Assert.Equal(1, harness.Inner.ResponseCalls);
        Assert.Equal(0, harness.SavedLines);
        Assert.DoesNotContain(harness.Logs, l => l.Message.StartsWith(WarningLine, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Stream_ShouldEndWithError500AndNoDone_WhenDeferredExtractionFailsAfterCallD()
    {
        // Arrange (stream): fail the extraction on call D's last update, after deltas went out.
        var extractor = new GatedResortExtractService();
        var harness = ResortHarness(
            extractor,
            OrchestratorHarness.AnswerScript("{\"answer\":\"Pools ", "galore.\"}"),
            callDGate: (_, update, _) =>
            {
                if (update == 1)
                {
                    extractor.Gate.TrySetException(new HttpRequestException("extractor failed"));
                }

                return Task.CompletedTask;
            });
        var (controller, _, body) = harness.Controller(CancellationToken.None);

        // Act
        await controller.Stream(OrchestratorHarness.Request(Prompt));

        // Assert
        var frames = Frames(body);
        Assert.Contains(frames, f => f.Name == "delta");
        Assert.DoesNotContain(frames, f => f.Name == "done");
        Assert.Equal("error", frames[^1].Name);
        Assert.Equal("{\"status\":500,\"errorMessage\":\"Shelly could not process the request.\"}", frames[^1].Raw);
        Assert.Equal(0, harness.SavedLines);
    }

    [Fact]
    public async Task HandleAsync_ShouldPropagateCallDException_AndWarn_WhenDeferredAlsoFails()
    {
        // Arrange
        var extractor = new GatedResortExtractService();
        var deferredFailure = new HttpRequestException("extractor failed");
        extractor.Gate.SetException(deferredFailure);
        var callDFailure = new InvalidOperationException("model failed");
        var harness = ResortHarness(
            extractor,
            OrchestratorHarness.AnswerScript("{\"answer\":\"Pools ", "galore.\"}"),
            beforeStreamedUpdate: (_, update) =>
            {
                if (update == 1)
                {
                    throw callDFailure;
                }
            });

        // Act
        var exception = await Record.ExceptionAsync(() =>
            harness.Orchestrator.HandleAsync(SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), new RecordingChatEventSink(), CancellationToken.None));

        // Assert
        Assert.Same(callDFailure, exception);
        Assert.Contains(harness.Logs, l => l.Level == LogLevel.Warning
            && l.Message.StartsWith(WarningLine, StringComparison.Ordinal)
            && ReferenceEquals(l.Exception, deferredFailure));
    }

    [Fact]
    public async Task HandleAsync_ShouldAwaitDeferredExtraction_BeforeCatalogFaultLeaves()
    {
        // Arrange: the catalog fetch faults before call D (a connect timeout surfaces as a
        // cancellation-type exception, which the registry rethrows rather than caching as Empty).
        var extractor = new GatedResortExtractService();
        var catalogFault = new TaskCanceledException("MCP connect timed out");
        var source = new FakeMcpToolSource(FakeMcpToolSource.ResortTool) { ConnectFailure = _ => catalogFault };
        var harness = ResortHarness(
            extractor,
            OrchestratorHarness.AnswerScript("{\"answer\":\"unused\"}"),
            toolSource: source);

        // Act
        var turn = Record.ExceptionAsync(async () =>
        {
            try
            {
                await harness.Orchestrator.HandleAsync(SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), CancellationToken.None);
            }
            finally
            {
                extractor.Add("handle-exited");
            }
        });
        await Eventually.TrueAsync(() => source.ConnectCalls == 1, "the catalog fetch to fault");
        await extractor.Started.Task.WaitAsync(TestTimeout);

        // The turn cannot finish while the extraction is gated. (A bounded negative check: correct
        // code never completes here; code that skipped the wait would complete well within it.)
        var exitedBeforeRelease = await Task.WhenAny(turn, Task.Delay(NegativeWait)) == turn;
        extractor.Gate.SetResult(new ResortExtractionResult { HotelName = "Grand Oasis" });
        var exception = await turn.WaitAsync(TestTimeout);

        // Assert: the deferred fake completed first; the original exception propagated.
        Assert.False(exitedBeforeRelease);
        Assert.Same(catalogFault, exception);
        Assert.Equal(new[] { "deferred-completed", "handle-exited" }, extractor.Order);
        Assert.Equal(0, harness.Inner.ResponseCalls);
        Assert.Equal("Grand Oasis", harness.Memory.Get(SessionId)!.ResortState!.HotelName);
        Assert.DoesNotContain(harness.Logs, l => l.Message.StartsWith(WarningLine, StringComparison.Ordinal));
    }

    [Fact]
    public async Task HandleAsync_ShouldAwaitCancelledDeferredExtraction_WithoutWarning_WhenCatalogFetchIsCancelled()
    {
        // Arrange: the catalog load hangs; the caller's token is cancelled while it is in flight.
        // The extraction's cancellation is held on a second gate, so the wait for it is observable.
        var holdCancellation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var extractor = new GatedResortExtractService { HoldCancellation = holdCancellation.Task };
        var connectEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseConnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new FakeMcpToolSource(FakeMcpToolSource.ResortTool)
        {
            ConnectGate = async (_, _) =>
            {
                connectEntered.TrySetResult();
                await releaseConnect.Task;
            }
        };
        var harness = ResortHarness(
            extractor,
            OrchestratorHarness.AnswerScript("{\"answer\":\"unused\"}"),
            toolSource: source);
        using var caller = new CancellationTokenSource();

        // Act
        var turn = Record.ExceptionAsync(async () =>
        {
            try
            {
                await harness.Orchestrator.HandleAsync(SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), caller.Token);
            }
            finally
            {
                extractor.Add("handle-exited");
            }
        });
        await connectEntered.Task.WaitAsync(TestTimeout);
        await extractor.Started.Task.WaitAsync(TestTimeout);
        caller.Cancel();
        var exitedBeforeRelease = await Task.WhenAny(turn, Task.Delay(NegativeWait)) == turn;
        holdCancellation.SetResult();
        var exception = await turn.WaitAsync(TestTimeout);
        var logs = Snapshot(harness);

        // The catalog load is still in flight on the registry's own token; let it finish.
        releaseConnect.SetResult();

        // Assert
        Assert.False(exitedBeforeRelease);
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
        Assert.Equal(new[] { "deferred-cancelled", "handle-exited" }, extractor.Order);
        Assert.DoesNotContain(logs, l => l.Message.StartsWith(WarningLine, StringComparison.Ordinal));
        Assert.Equal(0, harness.Inner.ResponseCalls);
    }

    // ---------------------------------------------------------------- helpers

    private static ALG.AI.Agentic.Core.ChatLatencySettings Deferring() => new()
    {
        ToolCatalogRefreshInterval = TimeSpan.Zero,
        SpeculativePackageExtraction = false,
        DeferResortAndMenuExtraction = true,
        SkipUnusedPackageFollowUp = false
    };

    private static OrchestratorHarness DeferringHarness(
        UserIntent intent,
        out TaskCompletionSource callDDone,
        GatedResortExtractService? extractor = null,
        GatedMenuExtractService? menuExtractor = null)
    {
        callDDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var memory = OrchestratorHarness.NewMemory();

        return new OrchestratorHarness(
            intent,
            OrchestratorHarness.AnswerScript("{\"answer\":\"Pools ", "galore.\"}"),
            latency: Deferring(),
            resortStateManager: extractor is null ? null : new ResortConversationStateManager(memory, extractor),
            menuStateManager: menuExtractor is null ? null : new RestaurantMenuConversationStateManager(memory, menuExtractor),
            memory: memory);
    }

    /// <summary>A harness whose resort state manager is the real one, sharing the harness's memory.</summary>
    private static OrchestratorHarness ResortHarness(
        GatedResortExtractService extractor,
        IReadOnlyList<IReadOnlyList<Microsoft.Extensions.AI.ChatResponseUpdate>> scripts,
        Action<int, int>? beforeStreamedUpdate = null,
        Func<int, int, CancellationToken, Task>? callDGate = null,
        FakeMcpToolSource? toolSource = null)
    {
        var memory = OrchestratorHarness.NewMemory();

        return new OrchestratorHarness(
            UserIntent.Resort,
            scripts,
            beforeStreamedUpdate: beforeStreamedUpdate,
            latency: Deferring(),
            toolSource: toolSource,
            resortStateManager: new ResortConversationStateManager(memory, extractor),
            callDGate: callDGate,
            memory: memory);
    }

    private static List<OrchestratorHarness.LogEntry> Snapshot(OrchestratorHarness harness)
    {
        lock (harness.Logs)
        {
            return harness.Logs.ToList();
        }
    }

    private static void SignalWhenAnswered(RecordedEvent e, TaskCompletionSource callDDone)
    {
        if (e.Name == "delta" && e.Payload.GetProperty("text").GetString()!.Contains("galore", StringComparison.Ordinal))
        {
            callDDone.TrySetResult();
        }
    }

    private static void AssertStatusSequence(RecordingChatEventSink sink)
    {
        var statuses = sink.NonStepEvents.Where(e => e.Name == "status").Select(e => e.Step).ToList();
        Assert.Equal(new[] { "intent", "extracting", "answering" }, statuses);
        Assert.Equal("done", sink.Events[^1].Name);
        Assert.Single(sink.Events, e => e.Terminal);
    }

    private static List<(string Name, string Raw)> Frames(MemoryStream body)
    {
        var text = Encoding.UTF8.GetString(body.ToArray());
        return text
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Where(raw => !raw.StartsWith(':'))
            .Select(raw =>
            {
                var lines = raw.Split('\n');
                return (lines[0]["event: ".Length..], lines[1]["data: ".Length..]);
            })
            .ToList();
    }
}

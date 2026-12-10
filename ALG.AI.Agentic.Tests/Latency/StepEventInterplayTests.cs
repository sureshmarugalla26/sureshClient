using System.Text;
using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.StateManagement.Models;
using Microsoft.Extensions.AI;

namespace ALG.AI.Agentic.Tests.Latency;

/// <summary>
/// Spec 0003 AC18 (the single home of the deferred/speculative step-interplay evidence; spec 0002
/// points here): spec 0002's step semantics hold under deferral and speculation, and step calls
/// never overlap.
/// </summary>
public sealed class StepEventInterplayTests
{
    private const string SessionId = OrchestratorHarness.SessionId;
    private const string Prompt = "What pools does the Grand Oasis have?";
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    private static readonly string[] DataEvents =
    {
        "packages", "restaurantMenu", "hotelImages", "followups"
    };

    [Fact]
    public async Task HandleAsync_ShouldCompleteDeferredTripDetails_AfterCallD_BeforeDataEvents()
    {
        // Arrange: the deferred resort extraction is a plain TCS; call D pauses after its first delta.
        var resort = new GatedResortStateManager();
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = new OrchestratorHarness(
            UserIntent.Resort,
            CallDScripts(),
            latency: Latency(defer: true),
            toolSource: FakeMcpToolSource.WithShellyTools(),
            resortStateManager: resort,
            callDGate: async (call, update, _) =>
            {
                if (call == 1 && update == 1)
                {
                    paused.TrySetResult();
                    await resume.Task;
                }
            });
        var sink = new CountingStepSink(new RecordingChatEventSink());
        var late = new ResortConversationState { SessionId = SessionId, HotelName = "Late Hotel" };

        // Act
        var turn = harness.Orchestrator.HandleAsync(SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);
        await paused.Task.WaitAsync(TestTimeout);

        // 1-2. Complete the TCS on the test thread, then wait for the observable sync point: the
        //      deferred continuation has assigned ResortState.
        resort.Completion.SetResult(late);
        await Eventually.TrueAsync(() => ReferenceEquals(harness.Memory.Get(SessionId)?.ResortState, late), "the deferred continuation");

        // 3. The continuation sent nothing: no tripDetails.done yet (call D is still paused).
        var whilePaused = Labels(sink.Inner);
        Assert.DoesNotContain("step:tripDetails:done", whilePaused);
        Assert.Contains("delta", whilePaused);

        // 4. Release call D.
        resume.SetResult();
        await turn.WaitAsync(TestTimeout);

        // Assert
        var labels = Labels(sink.Inner);
        var tripDone = labels.IndexOf("step:tripDetails:done");
        var lastDelta = labels.LastIndexOf("delta");
        var firstData = labels.FindIndex(l => DataEvents.Contains(l));
        var sweep = labels.IndexOf("step:answer:done");
        var done = labels.IndexOf("done");

        // 5. After call D's last frame, before the first data event, the sweep and done.
        Assert.True(lastDelta >= 0 && tripDone > lastDelta, string.Join(", ", labels));
        Assert.Equal("followups", labels[firstData]);
        Assert.True(tripDone < firstData, string.Join(", ", labels));
        Assert.True(tripDone < sweep && sweep < done, string.Join(", ", labels));

        // 6. The detail carries the late-extracted hotel name; done.steps lists tripDetails in start order.
        var tripFrame = sink.Inner.StepFrames.Single(f => f.StepId == "tripDetails" && f.StepState == "done");
        Assert.Equal("Late Hotel", tripFrame.StepDetail.GetProperty("hotelName").GetString());
        var startOrder = sink.Inner.StepFrames.Where(f => f.StepState == "running").Select(f => f.StepId).ToList();
        var doneSteps = DoneStepIds(sink.Inner);
        Assert.Equal(startOrder, doneSteps);
        Assert.Equal(new[] { "understand", "tripDetails", "lookup-1", "answer" }, doneSteps);

        // 7. Exactly one running (after status extracting) and one done.
        Assert.Single(labels, l => l == "step:tripDetails:running");
        Assert.Single(labels, l => l == "step:tripDetails:done");
        Assert.True(labels.IndexOf("step:tripDetails:running") > labels.IndexOf("status:extracting"));

        // 8. Step calls never overlapped.
        Assert.Equal(1, sink.MaxConcurrentStepCalls);
        Assert.Equal(1, harness.ToolSource.ToolInvocations);
    }

    [Fact]
    public async Task HandleAsync_ShouldNotCompleteTripDetails_WhenDeferredExtractionFails()
    {
        // Arrange: the deferred extraction throws.
        var resort = new GatedResortStateManager();
        resort.Completion.SetException(new HttpRequestException("extractor failed"));
        var harness = new OrchestratorHarness(
            UserIntent.Resort,
            CallDScripts(),
            latency: Latency(defer: true),
            toolSource: FakeMcpToolSource.WithShellyTools(),
            resortStateManager: resort);
        var sink = new CountingStepSink(new RecordingChatEventSink());

        // Act
        var exception = await Record.ExceptionAsync(() =>
            harness.Orchestrator.HandleAsync(SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None));

        // Assert: no tripDetails.done, no closing sweep, no done; step calls never overlapped.
        Assert.IsType<HttpRequestException>(exception);
        var labels = Labels(sink.Inner);
        Assert.Contains("step:tripDetails:running", labels);
        Assert.DoesNotContain("step:tripDetails:done", labels);
        Assert.DoesNotContain("step:answer:done", labels);
        Assert.DoesNotContain("done", labels);
        Assert.Equal(1, sink.MaxConcurrentStepCalls);

        // And through the stream endpoint, the turn ends in error.
        var resort2 = new GatedResortStateManager();
        resort2.Completion.SetException(new HttpRequestException("extractor failed"));
        var streamHarness = new OrchestratorHarness(
            UserIntent.Resort,
            CallDScripts(),
            latency: Latency(defer: true),
            toolSource: FakeMcpToolSource.WithShellyTools(),
            resortStateManager: resort2);
        var (controller, _, body) = streamHarness.Controller(CancellationToken.None);
        await controller.Stream(OrchestratorHarness.Request(Prompt));
        var frames = Encoding.UTF8.GetString(body.ToArray()).Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("event: error\n", frames[^1], StringComparison.Ordinal);
        Assert.DoesNotContain(frames, f => f.StartsWith("event: done\n", StringComparison.Ordinal));
        Assert.DoesNotContain(frames, f => f.StartsWith("event: step\n", StringComparison.Ordinal) && f.Contains("\"id\":\"tripDetails\",\"kind\":\"tripDetails\",\"state\":\"done\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HandleAsync_ShouldNotStartTripDetails_WhenSpeculationDiscarded()
    {
        // Arrange: speculation on, a prompt that passes the gate (rev 6), intent General (a miss).
        const string tripPrompt = "Any vacation deals this year?";
        var extract = new CountingPackageExtractService(CountingPackageExtractService.Ready);
        var harness = new OrchestratorHarness(
            UserIntent.General,
            OrchestratorHarness.AnswerScript("{\"answer\":\"Sunny.\"}"),
            latency: Latency(speculate: true),
            packageExtractService: extract);
        var sink = new CountingStepSink(new RecordingChatEventSink());

        // Act
        await harness.Orchestrator.HandleAsync(SessionId, tripPrompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(tripPrompt), sink, CancellationToken.None);

        // Assert
        Assert.Equal(1, extract.ExtractCalls);
        Assert.DoesNotContain(sink.Inner.StepFrames, f => f.StepId == "tripDetails");
        Assert.DoesNotContain(DoneStepIds(sink.Inner), id => id == "tripDetails");
        Assert.Equal(new[] { "understand", "answer" }, DoneStepIds(sink.Inner));
        Assert.Equal(1, sink.MaxConcurrentStepCalls);
    }

    [Fact]
    public async Task HandleAsync_ShouldKeepStepOrder_WhenSpeculationHits()
    {
        // Arrange: a ready package turn, with speculation on and off.
        var on = ReadyPackageHarness(speculate: true, out var onExtract);
        var off = ReadyPackageHarness(speculate: false, out _);
        var onSink = new CountingStepSink(new RecordingChatEventSink());
        var offSink = new CountingStepSink(new RecordingChatEventSink());

        // Act: a prompt with trip signals, so the gate (rev 6) lets speculation start.
        const string tripPrompt = "Cancun in March for 5 nights";
        await on.Orchestrator.HandleAsync(SessionId, tripPrompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(tripPrompt), onSink, CancellationToken.None);
        await off.Orchestrator.HandleAsync(SessionId, tripPrompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(tripPrompt), offSink, CancellationToken.None);

        // Assert: a hit, tripDetails.done before status searching, and the same steps in the same order.
        Assert.Equal(1, onExtract.ExtractCalls);
        Assert.Contains("speculation=hit", on.Timings.Format(), StringComparison.Ordinal);

        var labels = Labels(onSink.Inner);
        var searching = labels.IndexOf("status:searching");
        Assert.True(searching >= 0, string.Join(", ", labels));
        Assert.True(labels.IndexOf("step:tripDetails:done") < searching, string.Join(", ", labels));

        Assert.Equal(StepSequence(offSink.Inner), StepSequence(onSink.Inner));
        Assert.Equal(DoneStepIds(offSink.Inner), DoneStepIds(onSink.Inner));
        Assert.Equal(new[] { "understand", "tripDetails", "search", "answer" }, DoneStepIds(onSink.Inner));
        Assert.Equal(1, onSink.MaxConcurrentStepCalls);
    }

    private static OrchestratorHarness ReadyPackageHarness(bool speculate, out CountingPackageExtractService extract)
    {
        extract = new CountingPackageExtractService(CountingPackageExtractService.Ready);
        return new OrchestratorHarness(
            UserIntent.Package,
            latency: Latency(speculate: speculate, skipFollowUp: true),
            toolSource: FakeMcpToolSource.WithShellyTools(),
            packageExtractService: extract);
    }

    private static ChatLatencySettings Latency(bool speculate = false, bool defer = false, bool skipFollowUp = false) =>
        StateManagerFactory.Latency(speculate, defer, skipFollowUp);

    /// <summary>
    /// Call D. Round 1 calls GetResortContent; the function-invoking client runs the catalog's fake
    /// tool, whose resort-content result produces the followups data event. Round 2 is the answer.
    /// </summary>
    private static IReadOnlyList<IReadOnlyList<ChatResponseUpdate>> CallDScripts() => new IReadOnlyList<ChatResponseUpdate>[]
    {
        new List<ChatResponseUpdate> { StreamingChatCallTests.Call("c1", FakeMcpToolSource.ResortTool) },
        new List<ChatResponseUpdate>
        {
            new(ChatRole.Assistant, "{\"answer\":\"Here are ") { MessageId = "a2" },
            new(ChatRole.Assistant, "the pools.\"}") { MessageId = "a2" }
        }
    };

    private static List<string> Labels(RecordingChatEventSink sink) => sink.Events.ToList().Select(e => e.Name switch
    {
        "status" => $"status:{e.Step}",
        "step" => $"step:{e.StepId}:{e.StepState}",
        _ => e.Name
    }).ToList();

    private static List<string> StepSequence(RecordingChatEventSink sink) =>
        sink.StepFrames.Select(f => $"{f.StepId}:{f.StepState}").ToList();

    private static List<string?> DoneStepIds(RecordingChatEventSink sink) =>
        sink.Events.Single(e => e.Name == "done").Payload.GetProperty("steps").EnumerateArray()
            .Select(s => s.GetProperty("id").GetString())
            .ToList();
}

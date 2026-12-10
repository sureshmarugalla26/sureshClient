using System.Text.Json;
using MCPClient.API.Services.Streaming;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>Spec 0002: step tracking in ChatEventSinkBase. AC1 (frame shape), AC2 (tracking rules), AC7 (answer start).</summary>
public sealed class ChatStepTrackingTests
{
    [Fact]
    public async Task StepAsync_ShouldWriteRunningThenDoneWithElapsedMs()
    {
        // Arrange
        var clock = new ManualTimeProvider();
        var sink = new RecordingChatEventSink(timeProvider: clock);

        // Act
        await sink.StepStartedAsync("search", "search", null, CancellationToken.None);
        clock.Advance(TimeSpan.FromTicks(4_129_000));
        await sink.StepCompletedAsync("search", ChatStepDetails.Search(24, 0), CancellationToken.None);

        // Assert
        var frames = sink.StepFrames.ToList();
        Assert.Equal(2, frames.Count);
        Assert.Equal("{\"id\":\"search\",\"kind\":\"search\",\"state\":\"running\",\"elapsedMs\":null,\"detail\":null}", frames[0].Payload.GetRawText());
        Assert.Equal("{\"id\":\"search\",\"kind\":\"search\",\"state\":\"done\",\"elapsedMs\":412,\"detail\":{\"count\":24,\"shown\":0}}", frames[1].Payload.GetRawText());
        Assert.Equal(new[] { "step", "step" }, sink.Events.Select(e => e.Name));
    }

    [Fact]
    public async Task StepStartedAsync_ShouldIgnoreDuplicateId()
    {
        // Arrange
        var sink = new RecordingChatEventSink();

        // Act
        await sink.StepStartedAsync("understand", "understand", null, CancellationToken.None);
        await sink.StepStartedAsync("understand", "understand", ChatStepDetails.Intent(MCPClient.API.Intent.Models.UserIntent.Package), CancellationToken.None);

        // Assert
        var running = Assert.Single(sink.StepFrames);
        Assert.Equal(JsonValueKind.Null, running.StepDetail.ValueKind);
        Assert.Single(sink.Steps);
    }

    [Fact]
    public async Task StepCompletedAsync_ShouldIgnoreUnknownOrDoneId()
    {
        // Arrange
        var sink = new RecordingChatEventSink();
        await sink.StepStartedAsync("search", "search", null, CancellationToken.None);

        // Act
        await sink.StepCompletedAsync("unknown", ChatStepDetails.Search(1, 1), CancellationToken.None);
        await sink.StepCompletedAsync("search", ChatStepDetails.Search(2, 2), CancellationToken.None);
        await sink.StepCompletedAsync("search", ChatStepDetails.Search(3, 3), CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "running", "done" }, sink.StepFrames.Select(f => f.StepState));
        Assert.Equal(2, sink.StepFrames.Last().StepDetail.GetProperty("count").GetInt32());
        var step = Assert.Single(sink.Steps);
        Assert.Equal(new SearchStepDetail(2, 2), step.Detail);
    }

    [Fact]
    public async Task StepCompletedAsync_ShouldKeepStartDetail_WhenCompletionDetailIsNull()
    {
        // Arrange
        var sink = new RecordingChatEventSink();
        var start = ChatStepDetails.LookupStarted("GetResortContent");
        await sink.StepStartedAsync("lookup-1", "lookup", start, CancellationToken.None);

        // Act
        await sink.StepCompletedAsync("lookup-1", null, CancellationToken.None);

        // Assert
        var done = sink.StepFrames.Last();
        Assert.Equal("done", done.StepState);
        Assert.Equal("resort", done.StepDetail.GetProperty("target").GetString());
        Assert.Equal(start, Assert.Single(sink.Steps).Detail);
    }

    [Fact]
    public async Task Steps_ShouldListIdsInStartOrder_WithLatestState()
    {
        // Arrange
        var sink = new RecordingChatEventSink();

        // Act
        await sink.StepStartedAsync("understand", "understand", null, CancellationToken.None);
        await sink.StepStartedAsync("tripDetails", "tripDetails", null, CancellationToken.None);
        await sink.StepCompletedAsync("tripDetails", null, CancellationToken.None);
        var snapshot = sink.Steps;
        await sink.StepCompletedAsync("understand", null, CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "understand", "tripDetails" }, sink.Steps.Select(s => s.Id));
        Assert.Equal(new[] { "done", "done" }, sink.Steps.Select(s => s.State));
        Assert.Equal(new[] { "running", "done" }, snapshot.Select(s => s.State));
    }

    [Fact]
    public async Task CompleteOpenStepsAsync_ShouldCloseOpenStepsInStartOrder()
    {
        // Arrange
        var clock = new ManualTimeProvider();
        var sink = new RecordingChatEventSink(timeProvider: clock);
        await sink.StepStartedAsync("understand", "understand", null, CancellationToken.None);
        await sink.StepStartedAsync("lookup-1", "lookup", ChatStepDetails.LookupStarted("get_restaurant_menu"), CancellationToken.None);
        await sink.StepCompletedAsync("understand", ChatStepDetails.Intent(MCPClient.API.Intent.Models.UserIntent.Resort), CancellationToken.None);
        clock.Advance(TimeSpan.FromMilliseconds(5));
        await sink.StepStartedAsync("answer", "answer", null, CancellationToken.None);
        clock.Advance(TimeSpan.FromMilliseconds(7));
        var framesBefore = sink.StepFrames.Count();

        // Act
        await sink.CompleteOpenStepsAsync(CancellationToken.None);
        await sink.CompleteOpenStepsAsync(CancellationToken.None);

        // Assert: only the two open steps are closed, in start order, once.
        var swept = sink.StepFrames.Skip(framesBefore).ToList();
        Assert.Equal(new[] { "lookup-1", "answer" }, swept.Select(f => f.StepId));
        Assert.All(swept, f => Assert.Equal("done", f.StepState));
        Assert.Equal("menu", swept[0].StepDetail.GetProperty("target").GetString());
        Assert.Equal(12, swept[0].Payload.GetProperty("elapsedMs").GetInt64());
        Assert.Equal(7, swept[1].Payload.GetProperty("elapsedMs").GetInt64());
        Assert.Equal(JsonValueKind.Null, swept[1].StepDetail.ValueKind);
        Assert.All(sink.Steps, s => Assert.Equal("done", s.State));
        Assert.Equal(new[] { "understand", "lookup-1", "answer" }, sink.Steps.Select(s => s.Id));
    }

    [Fact]
    public async Task DoneFrames_ShouldEqualStepsEntries()
    {
        // Arrange
        var sink = new RecordingChatEventSink();
        await sink.StepStartedAsync("search", "search", null, CancellationToken.None);
        await sink.StepCompletedAsync("search", ChatStepDetails.Search(3, 0), CancellationToken.None);

        // Act
        var entry = JsonSerializer.SerializeToElement(sink.Steps.Single(), RecordingChatEventSink.SerializerOptions);

        // Assert
        Assert.Equal(sink.StepFrames.Last().Payload.GetRawText(), entry.GetRawText());
    }

    [Fact]
    public async Task DeltaAsync_ShouldStartAnswerStepOnce()
    {
        // Arrange
        var sink = new RecordingChatEventSink();

        // Act
        await sink.DeltaAsync(string.Empty, CancellationToken.None);
        await sink.DeltaAsync("a", CancellationToken.None);
        await sink.DeltaAsync("b", CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "status", "step", "delta", "delta" }, sink.Events.Select(e => e.Name));
        Assert.Equal("answering", sink.Events[0].Step);
        Assert.Equal("{\"id\":\"answer\",\"kind\":\"answer\",\"state\":\"running\",\"elapsedMs\":null,\"detail\":null}", sink.Events[1].Payload.GetRawText());
    }

    [Fact]
    public async Task StepTracking_ShouldNotDependOnWrites_ForNullSink()
    {
        // Arrange
        var sink = new NullChatEventSink();

        // Act
        await sink.StepStartedAsync("understand", "understand", null, CancellationToken.None);
        await sink.DeltaAsync("text", CancellationToken.None);
        await sink.CompleteOpenStepsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(new[] { "understand", "answer" }, sink.Steps.Select(s => s.Id));
        Assert.All(sink.Steps, s => Assert.Equal("done", s.State));
    }
}

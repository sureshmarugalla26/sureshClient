using System.Text;
using System.Text.Json;
using MCPClient.API.Services.Streaming;
using Microsoft.AspNetCore.Http;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>AC1 (headers, frames), AC9 (error frames), AC11 (keep-alive), AC13 (faulted sink).</summary>
public sealed class SseChatEventSinkTests
{
    private static readonly TimeSpan LongInterval = TimeSpan.FromMinutes(10);

    [Fact]
    public async Task StartAsync_ShouldSetSseHeaders()
    {
        // Arrange
        var (context, _) = NewContext();
        await using var sink = NewSink(context, LongInterval);

        // Act
        await sink.StartAsync(CancellationToken.None);

        // Assert
        Assert.Equal("text/event-stream; charset=utf-8", context.Response.ContentType);
        Assert.Equal("no-cache, no-transform", context.Response.Headers.CacheControl.ToString());
        Assert.Equal("no", context.Response.Headers["X-Accel-Buffering"].ToString());
        Assert.True(sink.IsStreaming);
    }

    [Fact]
    public async Task EventAsync_ShouldWriteWholeFrames()
    {
        // Arrange
        var (context, body) = NewContext();
        await using var sink = NewSink(context, LongInterval);
        await sink.StartAsync(CancellationToken.None);

        // Act
        await sink.StatusAsync("intent", null, CancellationToken.None);
        await sink.DeltaAsync("Line one\nLine \"two\"", CancellationToken.None);
        await sink.EventAsync("followups", new { followUpQuestion = "Q?", followupOptions = new[] { new { question = "A" } } }, CancellationToken.None);
        await sink.CompleteAsync("done", new { status = 200, errorMessage = (string?)null }, CancellationToken.None);

        // Assert (0001 frames, read without spec 0002's step frames)
        var frames = ParseFrames(Text(body)).Where(f => f.Name != "step").ToList();
        Assert.Equal(new[] { "status", "status", "delta", "followups", "done" }, frames.Select(f => f.Name));
        Assert.Equal("{\"step\":\"intent\",\"tool\":null}", frames[0].Data);
        Assert.Equal("answering", JsonDocument.Parse(frames[1].Data!).RootElement.GetProperty("step").GetString());
        Assert.Equal("Line one\nLine \"two\"", JsonDocument.Parse(frames[2].Data!).RootElement.GetProperty("text").GetString());
        Assert.Equal("{\"followUpQuestion\":\"Q?\",\"followupOptions\":[{\"question\":\"A\"}]}", frames[3].Data);
        Assert.Equal("{\"status\":200,\"errorMessage\":null}", frames[4].Data);
    }

    [Fact]
    public async Task StepAsync_ShouldWriteOneStepFrame()
    {
        // Arrange
        var (context, body) = NewContext();
        await using var sink = NewSink(context, LongInterval);
        await sink.StartAsync(CancellationToken.None);

        // Act
        await sink.StepStartedAsync("search", "search", null, CancellationToken.None);
        await sink.StepCompletedAsync("search", ChatStepDetails.Search(24, 0), CancellationToken.None);

        // Assert: one "event: step" with a one-line data each (the strict parser checks the framing).
        var frames = ParseFrames(Text(body));
        Assert.Equal(new[] { "step", "step" }, frames.Select(f => f.Name));
        Assert.Equal("{\"id\":\"search\",\"kind\":\"search\",\"state\":\"running\",\"elapsedMs\":null,\"detail\":null}", frames[0].Data);
        var done = JsonDocument.Parse(frames[1].Data!).RootElement;
        Assert.Equal("done", done.GetProperty("state").GetString());
        Assert.True(done.GetProperty("elapsedMs").GetInt64() >= 0);
        Assert.Equal("{\"count\":24,\"shown\":0}", done.GetProperty("detail").GetRawText());
        Assert.StartsWith("event: step\ndata: {", Text(body));
    }

    [Fact]
    public async Task CompleteAsync_ShouldWriteErrorFrameLast_AndIgnoreLaterWrites()
    {
        // Arrange
        var (context, body) = NewContext();
        await using var sink = NewSink(context, LongInterval);
        await sink.StartAsync(CancellationToken.None);

        // Act
        await sink.CompleteAsync("error", new { status = 400, errorMessage = "Message is required." }, CancellationToken.None);
        await sink.DeltaAsync("late", CancellationToken.None);
        await sink.EventAsync("packages", new { }, CancellationToken.None);
        await sink.CompleteAsync("done", new { }, CancellationToken.None);

        // Assert
        var frames = ParseFrames(Text(body));
        var only = Assert.Single(frames);
        Assert.Equal("error", only.Name);
        Assert.Equal("{\"status\":400,\"errorMessage\":\"Message is required.\"}", only.Data);
        Assert.False(sink.IsFaulted);
    }

    [Fact]
    public async Task KeepAlive_ShouldWriteOnInterval()
    {
        // Arrange
        var (context, body) = NewContext();
        await using var sink = NewSink(context, TimeSpan.FromMilliseconds(50));
        await sink.StartAsync(CancellationToken.None);

        // Act: interleave events with the keep-alive loop for ~500 ms.
        for (var i = 0; i < 10; i++)
        {
            await sink.EventAsync("tick", new { i, filler = new string('x', 2000) }, CancellationToken.None);
            await Task.Delay(50);
        }

        await sink.CompleteAsync("done", new { status = 200 }, CancellationToken.None);

        // Assert
        var frames = ParseFrames(Text(body));
        Assert.True(frames.Count(f => f.IsKeepAlive) >= 3, $"keep-alives: {frames.Count(f => f.IsKeepAlive)}");
        Assert.Equal(10, frames.Count(f => f.Name == "tick"));
        Assert.Equal("done", frames[^1].Name);
    }

    [Fact]
    public async Task KeepAlive_ShouldStopAfterComplete()
    {
        // Arrange
        var (context, body) = NewContext();
        var sink = NewSink(context, TimeSpan.FromMilliseconds(50));
        await sink.StartAsync(CancellationToken.None);
        await Task.Delay(200);

        // Act
        await sink.CompleteAsync("done", new { status = 200 }, CancellationToken.None);
        var lengthAfterComplete = body.Length;
        await Task.Delay(250);
        var lengthBeforeDispose = body.Length;
        await sink.DisposeAsync();
        await Task.Delay(150);

        // Assert
        Assert.Equal(lengthAfterComplete, lengthBeforeDispose);
        Assert.Equal(lengthAfterComplete, body.Length);
        var frames = ParseFrames(Text(body));
        Assert.Equal("done", frames[^1].Name);
        Assert.Contains(frames, f => f.IsKeepAlive);
    }

    [Fact]
    public async Task KeepAlive_ShouldStopAfterDispose()
    {
        // Arrange
        var (context, body) = NewContext();
        var sink = NewSink(context, TimeSpan.FromMilliseconds(50));
        await sink.StartAsync(CancellationToken.None);
        await Task.Delay(150);

        // Act
        await sink.DisposeAsync();
        var lengthAfterDispose = body.Length;
        await Task.Delay(200);
        await sink.EventAsync("late", new { }, CancellationToken.None);

        // Assert
        Assert.Equal(lengthAfterDispose, body.Length);
        Assert.All(ParseFrames(Text(body)), f => Assert.True(f.IsKeepAlive));
    }

    [Fact]
    public async Task DeltaAsync_ShouldFaultAndGoSilent_WhenBodyThrows()
    {
        // Arrange: the 4th write throws (1: status intent, 2: status answering, 3: step answer, 4: delta).
        var body = new ThrowingStream(failOnWrite: 4);
        var context = new DefaultHttpContext();
        context.Response.Body = body;
        await using var sink = NewSink(context, TimeSpan.FromMilliseconds(30));
        await sink.StartAsync(CancellationToken.None);
        await sink.StatusAsync("intent", null, CancellationToken.None);

        // Act
        await sink.DeltaAsync("first", CancellationToken.None);
        var attemptsAfterFault = body.WriteAttempts;
        var bytesAfterFault = body.BytesWritten;

        await sink.DeltaAsync("second", CancellationToken.None);
        await sink.EventAsync("packages", new { packages = Array.Empty<object>() }, CancellationToken.None);
        await sink.CompleteAsync("done", new { status = 200 }, CancellationToken.None);
        await Task.Delay(200);

        // Assert
        Assert.True(sink.IsFaulted);
        Assert.Equal(attemptsAfterFault, body.WriteAttempts);
        Assert.Equal(bytesAfterFault, body.BytesWritten);
        Assert.All(ParseFrames(Encoding.UTF8.GetString(body.ToArray())), f => Assert.NotEqual("delta", f.Name));
    }

    [Fact]
    public async Task EventAsync_ShouldThrow_WhenPayloadSerializationFails()
    {
        // Arrange
        var (context, body) = NewContext();
        await using var sink = NewSink(context, LongInterval);
        await sink.StartAsync(CancellationToken.None);

        // Act
        var exception = await Record.ExceptionAsync(() =>
            sink.EventAsync("packages", new ThrowingPayload(), CancellationToken.None));
        await sink.CompleteAsync("error", new { status = 500, errorMessage = "Shelly could not process the request." }, CancellationToken.None);

        // Assert
        Assert.NotNull(exception);
        Assert.False(sink.IsFaulted);
        var frames = ParseFrames(Text(body));
        Assert.Equal("error", Assert.Single(frames).Name);
    }

    private static (DefaultHttpContext Context, MemoryStream Body) NewContext()
    {
        var context = new DefaultHttpContext();
        var body = new MemoryStream();
        context.Response.Body = body;
        return (context, body);
    }

    private static SseChatEventSink NewSink(HttpContext context, TimeSpan interval) =>
        new(context.Response, RecordingChatEventSink.SerializerOptions, interval);

    private static string Text(MemoryStream body) => Encoding.UTF8.GetString(body.ToArray());

    /// <summary>
    /// Parses SSE text strictly: every frame ends with a blank line, is either one comment line or
    /// an <c>event:</c> line followed by exactly one <c>data:</c> line.
    /// </summary>
    private static List<SseFrame> ParseFrames(string text)
    {
        Assert.True(text.Length == 0 || text.EndsWith("\n\n", StringComparison.Ordinal), "stream ends mid-frame");

        var frames = new List<SseFrame>();

        foreach (var raw in text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = raw.Split('\n');

            if (lines.Length == 1 && lines[0] == ": keep-alive")
            {
                frames.Add(new SseFrame(null, null, true));
                continue;
            }

            Assert.Equal(2, lines.Length);
            Assert.StartsWith("event: ", lines[0]);
            Assert.StartsWith("data: ", lines[1]);
            var data = lines[1]["data: ".Length..];
            using var _ = JsonDocument.Parse(data);
            frames.Add(new SseFrame(lines[0]["event: ".Length..], data, false));
        }

        return frames;
    }

    private sealed record SseFrame(string? Name, string? Data, bool IsKeepAlive);

    private sealed class ThrowingPayload
    {
        public string Value => throw new InvalidOperationException("Not serializable.");
    }
}

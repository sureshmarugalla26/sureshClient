using System.Text;
using System.Text.Json;
using MCPClient.API.Intent.Models;
using Microsoft.Extensions.Logging;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// ChatController.Stream called in-process over a DefaultHttpContext: headers and framing (AC1),
/// error precedence (AC9, Controller step 5) and disconnect handling (AC10). Not a substitute for
/// the manual curl evidence; HTTP-level behavior (400 problem+json, unbuffered delivery) is not
/// exercised here.
/// </summary>
public sealed class ChatControllerStreamTests
{
    [Fact]
    public async Task Stream_ShouldWriteSseHeadersAndEndWithDone_ForGreeting()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        var (controller, context, body) = harness.Controller(CancellationToken.None);

        // Act
        await controller.Stream(OrchestratorHarness.Request("hi"));

        // Assert
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("text/event-stream; charset=utf-8", context.Response.ContentType);
        Assert.Equal("no-cache, no-transform", context.Response.Headers.CacheControl.ToString());
        Assert.Equal("no", context.Response.Headers["X-Accel-Buffering"].ToString());

        var frames = Frames(body);
        Assert.Equal(new[] { "status", "status", "delta", "followups", "done" }, frames.Where(f => f.Name != "step").Select(f => f.Name));
        Assert.Equal("Welcome! Great to have you here.", frames[^1].Data.GetProperty("assistant").GetString());
        Assert.Equal(1, harness.SavedLines);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Stream_ShouldWriteSingleError400_WhenMessageIsBlank(string? message)
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        var (controller, _, body) = harness.Controller(CancellationToken.None);

        // Act
        await controller.Stream(OrchestratorHarness.Request(message));

        // Assert
        var frame = Assert.Single(Frames(body));
        Assert.Equal("error", frame.Name);
        Assert.Equal("{\"status\":400,\"errorMessage\":\"Message is required.\"}", frame.Raw);
        Assert.Equal(0, harness.SavedLines);
    }

    [Fact]
    public async Task Stream_ShouldEndWithError500AndNoDone_WhenCallDFailsAfterDeltas()
    {
        // Arrange
        var harness = new OrchestratorHarness(
            UserIntent.General,
            OrchestratorHarness.AnswerScript("Grace Bay is ", "calm and ", "unreached"),
            beforeStreamedUpdate: (_, update) =>
            {
                if (update == 2)
                {
                    throw new InvalidOperationException("model failed");
                }
            });
        var (controller, _, body) = harness.Controller(CancellationToken.None);

        // Act
        await controller.Stream(OrchestratorHarness.Request("Tell me about Grace Bay"));

        // Assert
        var frames = Frames(body);
        Assert.Contains(frames, f => f.Name == "delta");
        Assert.DoesNotContain(frames, f => f.Name == "done");
        Assert.Equal("error", frames[^1].Name);
        Assert.Equal("{\"status\":500,\"errorMessage\":\"Shelly could not process the request.\"}", frames[^1].Raw);
        Assert.Single(frames, f => f.Name is "error" or "done");
        Assert.Equal(0, harness.SavedLines);
        Assert.Contains(harness.Logs, l => l.Level == LogLevel.Error && l.Exception is InvalidOperationException);
    }

    [Fact]
    public async Task Stream_ShouldEndWithError499_WhenCancelledWithoutClientAbort()
    {
        // Arrange: e.g. an SDK HTTP timeout surfacing as a cancellation.
        var harness = new OrchestratorHarness(
            UserIntent.General,
            OrchestratorHarness.AnswerScript("Hello ", "there"),
            beforeStreamedUpdate: (_, update) =>
            {
                if (update == 1)
                {
                    throw new TaskCanceledException("timeout");
                }
            });
        var (controller, _, body) = harness.Controller(CancellationToken.None);

        // Act
        await controller.Stream(OrchestratorHarness.Request("hello?"));

        // Assert
        var frames = Frames(body);
        Assert.Equal("error", frames[^1].Name);
        Assert.Equal("{\"status\":499,\"errorMessage\":\"Chat request was cancelled.\"}", frames[^1].Raw);
        Assert.Contains(harness.Logs, l => l.Level == LogLevel.Warning && l.Message == "Shelly chat request was cancelled.");
        Assert.Equal(0, harness.SavedLines);
    }

    [Fact]
    public async Task Stream_ShouldWriteNothingMoreAndLogDisconnectOnce_WhenClientDisconnectsDuringCallD()
    {
        // Arrange
        using var aborted = new CancellationTokenSource();
        var modelTokenCancelled = false;
        var harness = new OrchestratorHarness(
            UserIntent.General,
            OrchestratorHarness.AnswerScript("Part one ", "part two ", "part three"),
            beforeStreamedUpdate: (_, update) =>
            {
                if (update == 1)
                {
                    aborted.Cancel();
                    modelTokenCancelled = true;
                }
            });
        var (controller, _, body) = harness.Controller(aborted.Token);

        // Act
        var exception = await Record.ExceptionAsync(() => controller.Stream(OrchestratorHarness.Request("Tell me more")));

        // Assert
        Assert.Null(exception);
        Assert.True(modelTokenCancelled);
        var frames = Frames(body);
        Assert.DoesNotContain(frames, f => f.Name is "error" or "done");
        Assert.Single(harness.Logs, l => l.Message.StartsWith(OrchestratorHarness.DisconnectLine, StringComparison.Ordinal));
        Assert.DoesNotContain(harness.Logs, l => l.Level == LogLevel.Error && l.Message == "Shelly chat failed.");
        Assert.Equal(0, harness.SavedLines);
    }

    [Fact]
    public async Task Stream_ShouldLogErrorWithoutWriting_WhenNonCancellationFailureFollowsDisconnect()
    {
        // Arrange
        using var aborted = new CancellationTokenSource();
        var harness = new OrchestratorHarness(
            UserIntent.General,
            OrchestratorHarness.AnswerScript("Part one ", "part two"),
            beforeStreamedUpdate: (_, update) =>
            {
                if (update == 1)
                {
                    aborted.Cancel();
                    throw new InvalidOperationException("real bug");
                }
            });
        var (controller, _, body) = harness.Controller(aborted.Token);

        // Act
        await controller.Stream(OrchestratorHarness.Request("Tell me more"));

        // Assert
        Assert.DoesNotContain(Frames(body), f => f.Name is "error" or "done");
        Assert.Contains(harness.Logs, l => l.Level == LogLevel.Error && l.Exception is InvalidOperationException);
        Assert.DoesNotContain(harness.Logs, l => l.Message.StartsWith(OrchestratorHarness.DisconnectLine, StringComparison.Ordinal));
        Assert.Equal(0, harness.SavedLines);
    }

    [Fact]
    public async Task ChatOld_ShouldReturnEnvelopeAndWriteNothingToBody_IndependentOfStream()
    {
        // Rollback sensor: removing the stream route must leave chatOld's contract intact.
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        var (controller, context, body) = harness.Controller(CancellationToken.None);

        // Act
        var result = await controller.Prompt(OrchestratorHarness.Request("hi"), CancellationToken.None);

        // Assert
        Assert.Equal(200, result.Status);
        Assert.Null(result.ErrorMessage);
        var data = Assert.IsType<MCPClient.API.Models.Chat.ChatResponseData>(result.Data);
        Assert.Equal("Welcome! Great to have you here.", data.Assistant);
        Assert.Equal(0, body.Length);
        Assert.Null(context.Response.ContentType);
        Assert.Equal(1, harness.SavedLines);
    }

    private static List<Frame> Frames(MemoryStream body)
    {
        var text = Encoding.UTF8.GetString(body.ToArray());
        Assert.True(text.Length == 0 || text.EndsWith("\n\n", StringComparison.Ordinal), "stream ends mid-frame");

        return text
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Where(raw => !raw.StartsWith(':'))
            .Select(raw =>
            {
                var lines = raw.Split('\n');
                Assert.Equal(2, lines.Length);
                Assert.StartsWith("event: ", lines[0]);
                Assert.StartsWith("data: ", lines[1]);
                var data = lines[1]["data: ".Length..];
                return new Frame(lines[0]["event: ".Length..], data, JsonDocument.Parse(data).RootElement.Clone());
            })
            .ToList();
    }

    private sealed record Frame(string Name, string Raw, JsonElement Data);
}

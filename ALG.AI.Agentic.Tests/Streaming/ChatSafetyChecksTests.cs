using System.Text;
using System.Text.Json;
using ALG.AI.Agentic.Core;
using MCPClient;
using MCPClient.API.Intent.Models;
using MCPClient.API.Models.Chat;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// The PII, toxicity and content-safety checks guard every route into the agent: a blocked message gets the
/// fixed reply and never reaches the orchestrator, on the stream as on the JSON routes.
/// </summary>
public sealed class ChatSafetyChecksTests
{
    // Spec 0013: the table's exact text, hard-coded rather than read from Constants.
    private const string OutsideLine = "That request falls outside what I can help with.";
    private const string PiiLine = "Sensitive information (PII) is found.";
    private const string PiiMessage = "my card is 4111 1111 1111 1111";

    [Fact]
    public async Task PromptRoute_ShouldBlock_WhenToxic()
    {
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        harness.Toxicity.Scores = new ToxicityScores { Toxic = 0.9 };
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        var result = await controller.Prompt(OrchestratorHarness.Request("bad words"), CancellationToken.None);

        var data = Assert.IsType<ChatResponseData>(result.Data);
        // Spec 0013 AC16: the exact literal, with no leading space.
        Assert.Equal(OutsideLine, data.Assistant);
        Assert.Equal(0, harness.SavedLines);
    }

    [Fact]
    public async Task StreamRoute_ShouldBlock_WhenToxic()
    {
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        harness.Toxicity.Scores = new ToxicityScores { Toxic = 0.9 };
        var (controller, _, body) = harness.Controller(CancellationToken.None);

        await controller.Stream(OrchestratorHarness.Request("bad words"));

        var text = Encoding.UTF8.GetString(body.ToArray());
        Assert.Contains("event: done", text);
        Assert.Contains(Constants.TOXICITY_DETECT_MSG, text);
        Assert.Equal(0, harness.SavedLines);
    }

    [Fact]
    public async Task StreamRoute_ShouldBlock_WhenContentSafetyFlags()
    {
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        harness.ContentSafety.Result = new ContentSafetyResult { HateSeverity = 4 };
        var (controller, _, body) = harness.Controller(CancellationToken.None);

        await controller.Stream(OrchestratorHarness.Request("bad words"));

        // Spec 0013 AC16: the same exact text as toxicity.
        Assert.Equal(OutsideLine, Done(body).GetProperty("assistant").GetString());
        Assert.Equal(0, harness.SavedLines);
    }

    [Fact]
    public async Task StreamRoute_ShouldRunTheAgent_WhenNothingBlocks()
    {
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        await controller.Stream(OrchestratorHarness.Request("hi"));

        Assert.Equal(1, harness.SavedLines);
        // Spec 0013: every check ran, PII first, and none blocked.
        Assert.Equal(1, harness.Pii.Calls);
        Assert.Equal(1, harness.Toxicity.Calls);
        Assert.Equal(1, harness.ContentSafety.Calls);
    }

    // ================================================================
    // Spec 0013 AC12: PII
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldBlock_WhenPiiDetected()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        harness.Pii.Result = true;
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        // Act
        var result = await controller.Prompt(OrchestratorHarness.Request(PiiMessage), CancellationToken.None);

        // Assert
        Assert.Equal(200, result.Status);
        Assert.Equal(PiiLine, Assert.IsType<ChatResponseData>(result.Data).Assistant);
        AssertBlockedByPii(harness);
    }

    [Fact]
    public async Task StreamRoute_ShouldBlock_WhenPiiDetected()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        harness.Pii.Result = true;
        var (controller, _, body) = harness.Controller(CancellationToken.None);

        // Act
        await controller.Stream(OrchestratorHarness.Request(PiiMessage));

        // Assert
        Assert.Equal(PiiLine, Done(body).GetProperty("assistant").GetString());
        AssertBlockedByPii(harness);
    }

    // ================================================================
    // Spec 0013 AC15: a caller cancel during the PII check
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldReturn499_WhenCancelledDuringPiiCheck()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        harness.Pii.CancelDuringCheck = cancellation;
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        // Act
        var result = await controller.Prompt(OrchestratorHarness.Request("hi"), cancellation.Token);

        // Assert
        Assert.Equal(StatusCodes.Status499ClientClosedRequest, result.Status);
        Assert.Equal(1, harness.Pii.Calls);
        Assert.Equal(0, harness.Toxicity.Calls);
        Assert.Equal(0, harness.SavedLines);
        Assert.Null(harness.Memory.Get(OrchestratorHarness.SessionId));
    }

    [Fact]
    public async Task StreamRoute_ShouldNotRunAgent_WhenCancelledDuringPiiCheck()
    {
        // Arrange: the request-aborted token is the one cancelled mid-check.
        using var requestAborted = new CancellationTokenSource();
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        harness.Pii.CancelDuringCheck = requestAborted;
        var (controller, _, body) = harness.Controller(requestAborted.Token);

        // Act
        await controller.Stream(OrchestratorHarness.Request("hi"));

        // Assert: disconnect-only, so no terminal event at all.
        var text = Encoding.UTF8.GetString(body.ToArray());
        Assert.DoesNotContain("event: done", text);
        Assert.DoesNotContain("event: error", text);
        Assert.Contains(harness.Logs, l => l.Message.StartsWith(OrchestratorHarness.DisconnectLine, StringComparison.Ordinal));
        Assert.Equal(1, harness.Pii.Calls);
        Assert.Equal(0, harness.Toxicity.Calls);
        Assert.Equal(0, harness.SavedLines);
        Assert.Null(harness.Memory.Get(OrchestratorHarness.SessionId));
    }

    private static void AssertBlockedByPii(OrchestratorHarness harness)
    {
        // The orchestrator never ran and nothing was saved.
        Assert.Equal(0, harness.SavedLines);
        Assert.Null(harness.Memory.Get(OrchestratorHarness.SessionId));
        Assert.Equal(0, harness.Inner.ResponseCalls + harness.Inner.StreamingCalls);

        // The other two services never saw the message.
        Assert.Equal(0, harness.Toxicity.Calls);
        Assert.Equal(0, harness.ContentSafety.Calls);

        // The block is logged, and no log line carries the message.
        Assert.Contains(harness.Logs, l => l.Level == LogLevel.Warning && l.Message == "Prompt blocked by PII detection.");
        Assert.DoesNotContain(harness.Logs, l => l.Message.Contains("4111", StringComparison.Ordinal));
    }

    private static JsonElement Done(MemoryStream body)
    {
        var frame = Encoding.UTF8.GetString(body.ToArray())
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Single(raw => raw.StartsWith("event: done\n", StringComparison.Ordinal));

        return JsonDocument.Parse(frame.Split('\n')[1]["data: ".Length..]).RootElement.Clone();
    }
}

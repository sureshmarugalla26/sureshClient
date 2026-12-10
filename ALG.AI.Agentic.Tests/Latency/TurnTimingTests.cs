using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.Latency;

/// <summary>Spec 0003 AC13: one "Shelly turn timing" line per turn, with the per-step timings and marks.</summary>
public sealed class TurnTimingTests
{
    private const string TimingLine = "Shelly turn timing.";
    private const string Prompt = "SECRET-PROMPT-TEXT Cancun in December for 5 nights";

    [Fact]
    public async Task HandleAsync_ShouldLogPackageSteps_AndCachedCatalogOnSecondTurn()
    {
        // Arrange: a ready package turn with every switch on and a 10-minute catalog.
        var latency = new ChatLatencySettings();
        var source = FakeMcpToolSource.WithShellyTools();
        var first = PackageHarness(latency, source, registry: null);
        var second = PackageHarness(latency, source, first.ToolRegistry);

        // Act
        await first.Orchestrator.HandleAsync(OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), new RecordingChatEventSink(), CancellationToken.None);
        await second.Orchestrator.HandleAsync(OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), new RecordingChatEventSink(), CancellationToken.None);

        // Assert
        var steps = Steps(SingleTimingLine(first));
        foreach (var step in new[] { "intent", "packageExtract", "toolCatalog", "packageSearch" })
        {
            Assert.True(steps.ContainsKey(step), $"missing {step} in {string.Join(";", steps)}");
            Assert.True(long.TryParse(steps[step], out _));
        }

        Assert.Equal("hit", steps["speculation"]);
        Assert.Equal("skipped", steps["followUp"]);
        Assert.Equal("loaded", steps["catalog"]);
        Assert.Contains("Intent=Package", SingleTimingLine(first), StringComparison.Ordinal);
        Assert.Equal("cached", Steps(SingleTimingLine(second))["catalog"]);
        Assert.Equal(1, source.ConnectCalls);
    }

    [Fact]
    public async Task HandleAsync_ShouldLogResortSteps_WhenDeferred()
    {
        // Arrange
        var harness = new OrchestratorHarness(
            UserIntent.Resort,
            OrchestratorHarness.AnswerScript("{\"answer\":\"Pools.\"}"),
            latency: new ChatLatencySettings());

        // Act
        await harness.Orchestrator.HandleAsync(OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), new RecordingChatEventSink(), CancellationToken.None);

        // Assert
        var steps = Steps(SingleTimingLine(harness));
        foreach (var step in new[] { "intent", "resortExtract", "toolCatalog", "answerModel", "deferredWait" })
        {
            Assert.True(steps.ContainsKey(step), $"missing {step} in {string.Join(";", steps)}");
        }

        Assert.Equal("miss", steps["speculation"]);
        Assert.Equal("empty", steps["catalog"]);
    }

    [Fact]
    public async Task HandleAsync_ShouldLogOneLineWithUnknownIntent_WhenTurnFailsBeforeState()
    {
        // Arrange: intent detection itself throws.
        var harness = new OrchestratorHarness(
            UserIntent.General,
            intentService: new GatedIntentService(() => throw new InvalidOperationException("intent failed")));

        // Act
        var exception = await Record.ExceptionAsync(() =>
            harness.Orchestrator.HandleAsync(OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("Intent=unknown", SingleTimingLine(harness), StringComparison.Ordinal);
    }

    [Fact]
    public async Task HandleAsync_ShouldLogOneLine_WhenTurnFailsAfterState()
    {
        // Arrange: call D throws.
        var harness = new OrchestratorHarness(
            UserIntent.General,
            OrchestratorHarness.AnswerScript("{\"answer\":\"x\"}"),
            beforeStreamedUpdate: (_, _) => throw new InvalidOperationException("model failed"));

        // Act
        await Record.ExceptionAsync(() =>
            harness.Orchestrator.HandleAsync(OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), CancellationToken.None));

        // Assert
        var line = SingleTimingLine(harness);
        Assert.Contains("Intent=General", line, StringComparison.Ordinal);
        Assert.Contains("answerModel=", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(UserIntent.Greeting)]
    [InlineData(UserIntent.General)]
    public async Task HandleAsync_ShouldLogOneLineWithoutPromptText_OnSuccess(UserIntent intent)
    {
        // Arrange
        var harness = new OrchestratorHarness(intent, OrchestratorHarness.AnswerScript("{\"answer\":\"Hello.\"}"));

        // Act
        await harness.Orchestrator.HandleAsync(OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), new RecordingChatEventSink(), CancellationToken.None);

        // Assert
        var line = SingleTimingLine(harness);
        Assert.DoesNotContain("SECRET-PROMPT-TEXT", line, StringComparison.Ordinal);
        Assert.Contains($"Intent={intent}", line, StringComparison.Ordinal);
        Assert.Contains("TotalMs=", line, StringComparison.Ordinal);
    }

    private static OrchestratorHarness PackageHarness(ChatLatencySettings latency, FakeMcpToolSource source, McpToolRegistry? registry) =>
        new(
            UserIntent.Package,
            latency: latency,
            toolSource: source,
            toolRegistry: registry,
            packageExtractService: new CountingPackageExtractService(CountingPackageExtractService.Ready));

    private static string SingleTimingLine(OrchestratorHarness harness)
    {
        List<OrchestratorHarness.LogEntry> lines;
        lock (harness.Logs)
        {
            lines = harness.Logs.Where(l => l.Message.StartsWith(TimingLine, StringComparison.Ordinal)).ToList();
        }

        var line = Assert.Single(lines);
        Assert.Equal(LogLevel.Information, line.Level);
        return line.Message;
    }

    private static Dictionary<string, string> Steps(string line)
    {
        const string marker = ", Steps=";
        var steps = line[(line.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..];

        return steps
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => pair[1]);
    }
}

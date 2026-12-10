using MCPClient.Services;
using MCPClient.Services.Telemetry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace ALG.AI.Agentic.Tests.Telemetry;

/// <summary>The turn's model-token total, sent with the package search as ChatInputs token counts.</summary>
public sealed class TurnTokenUsageTests
{
    [Fact]
    public async Task Add_ShouldSumEveryCallInTheTurn_WhenCallsRunInParallel()
    {
        // Arrange
        TurnTokenUsage.Begin();

        // Act: a sequential call, then two in parallel (as the gate and the intent model run).
        TurnTokenUsage.Add(new UsageDetails { InputTokenCount = 100, OutputTokenCount = 10 });
        await Task.WhenAll(
            Task.Run(() => TurnTokenUsage.Add(new UsageDetails { InputTokenCount = 200, OutputTokenCount = 20 })),
            Task.Run(() => TurnTokenUsage.Add(new UsageDetails { InputTokenCount = 300, OutputTokenCount = 30 })));

        // Assert
        Assert.Equal(600, TurnTokenUsage.InputTokens);
        Assert.Equal(60, TurnTokenUsage.OutputTokens);
    }

    [Fact]
    public async Task Begin_ShouldStartFromZero_WhenANewTurnStarts()
    {
        // Arrange: a previous turn's usage.
        await Task.Run(() =>
        {
            TurnTokenUsage.Begin();
            TurnTokenUsage.Add(new UsageDetails { InputTokenCount = 500, OutputTokenCount = 50 });
        });

        // Act
        TurnTokenUsage.Begin();
        TurnTokenUsage.Add(new UsageDetails { InputTokenCount = 7, OutputTokenCount = 3 });

        // Assert
        Assert.Equal(7, TurnTokenUsage.InputTokens);
        Assert.Equal(3, TurnTokenUsage.OutputTokens);
    }

    [Fact]
    public async Task Add_ShouldCountNothing_WhenNoTurnStarted()
    {
        // A context that no turn has started in (nothing flows from the test runner).
        Task call;
        using (ExecutionContext.SuppressFlow())
        {
            call = Task.Run(() =>
            {
                TurnTokenUsage.Add(new UsageDetails { InputTokenCount = 100, OutputTokenCount = 10 });

                Assert.Equal(0, TurnTokenUsage.InputTokens);
                Assert.Equal(0, TurnTokenUsage.OutputTokens);
            });
        }

        await call;
    }

    [Fact]
    public void Add_ShouldIgnoreMissingUsage_WhenTheModelReturnsNone()
    {
        TurnTokenUsage.Begin();

        TurnTokenUsage.Add(null);
        TurnTokenUsage.Add(new UsageDetails { InputTokenCount = 40 });

        Assert.Equal(40, TurnTokenUsage.InputTokens);
        Assert.Equal(0, TurnTokenUsage.OutputTokens);
    }

    [Fact]
    public async Task ArizeChatClient_ShouldAddEachModelCallsUsageToTheTurn()
    {
        // Arrange: the real middleware over a model that reports its usage.
        TurnTokenUsage.Begin();
        var client = new ArizeChatClient(
            new UsageChatClient(new UsageDetails { InputTokenCount = 1200, OutputTokenCount = 85 }),
            new ArizeTracingService(),
            new LlmCostCalculator(null),
            captureMessages: false,
            NullLogger<ArizeChatClient>.Instance);

        // Act: two calls in the turn.
        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]);
        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]);

        // Assert
        Assert.Equal(2400, TurnTokenUsage.InputTokens);
        Assert.Equal(170, TurnTokenUsage.OutputTokens);
    }

    private sealed class UsageChatClient(UsageDetails usage) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")) { Usage = usage });

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}

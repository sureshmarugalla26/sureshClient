using MCPClient.API.Intent.Interfaces;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using ALG.AI.Agentic.Core;
using MCPClient.API.Services.Diagnostics;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// The package follow-up copied into conversation state (and from there onto the final response,
/// for turns with fewer than three filled arguments) must be plain question text, with the options
/// split out.
/// </summary>
public sealed class PackageFollowUpResponseTests
{
    private const string SessionId = "session-1";
    private const string Prompt = "all inclusive in Cancun";

    [Fact]
    public async Task BuildStateAsync_ShouldSplitJsonFollowUp_WhenFewerThanThreeFilledArguments()
    {
        // Arrange
        var stateManager = CreateStateManager(new PackageConversationState
        {
            ReadyForMcp = true,
            FilledArguments = 2,
            FollowUpQuestion =
                "{\"question\":\"How long would you like to stay?\",\"options\":[\"3-Night Getaway\",\"4-Night Getaway\"]}"
        });

        // Act
        var state = (await stateManager.BuildStateAsync(SessionId, Prompt, "JFK", new NullChatEventSink())).State;

        // Assert
        Assert.Equal("How long would you like to stay?", state.FollowUpQuestion);
        Assert.Equal(
            new[] { "3-Night Getaway", "4-Night Getaway" },
            state.FollowupOptions.Select(x => x.Question));
    }

    [Fact]
    public async Task BuildStateAsync_ShouldPreferThisTurnsOptions_OverExistingOptions()
    {
        // Arrange: spec 0005 AC12 (E8) — the package state still carries an earlier turn's options.
        var stateManager = CreateStateManager(new PackageConversationState
        {
            FilledArguments = 2,
            FollowUpQuestion = "{\"question\":\"How long would you like to stay?\",\"options\":[\"3-Night Getaway\"]}",
            FollowupOptions = new List<string> { "7-Night Escape" }
        });

        // Act
        var state = (await stateManager.BuildStateAsync(SessionId, Prompt, "JFK", new NullChatEventSink())).State;

        // Assert
        Assert.Equal("How long would you like to stay?", state.FollowUpQuestion);
        Assert.Equal(new[] { "3-Night Getaway" }, state.FollowupOptions.Select(x => x.Question));
    }

    [Fact]
    public async Task BuildStateAsync_ShouldKeepPlainFollowUp_WhenFewerThanThreeFilledArguments()
    {
        // Arrange
        var stateManager = CreateStateManager(new PackageConversationState
        {
            FilledArguments = 1,
            FollowUpQuestion = "Where are you flying from?"
        });

        // Act
        var state = (await stateManager.BuildStateAsync(SessionId, Prompt, "JFK", new NullChatEventSink())).State;

        // Assert
        Assert.Equal("Where are you flying from?", state.FollowUpQuestion);
        Assert.Empty(state.FollowupOptions);
    }

    private static ConversationStateManager CreateStateManager(PackageConversationState packageState)
    {
        return new ConversationStateManager(
            new ConversationStateMemory(new MemoryCache(new MemoryCacheOptions())),
            new PackageIntentService(),
            new FixedPackageStateManager(packageState),
            new UnusedResortStateManager(),
            new UnusedRestaurantMenuStateManager(),
            Options.Create(new ChatLatencySettings
            {
                ToolCatalogRefreshInterval = TimeSpan.Zero,
                SpeculativePackageExtraction = false,
                DeferResortAndMenuExtraction = false,
                SkipUnusedPackageFollowUp = false
            }),
            NullLogger<ConversationStateManager>.Instance,
            new TurnTimings(),
            ALG.AI.Agentic.Tests.Latency.FixedClock.Instance);
    }

    private sealed class PackageIntentService : IIntentService
    {
        public Task<UserIntent> GetIntentAsync(string userPrompt, ConversationState? previousState = null, CancellationToken cancellationToken = default)
            => Task.FromResult(UserIntent.Package);

        public async Task<IntentClassification> ClassifyAsync(string userPrompt, ConversationState? previousState = null, CancellationToken cancellationToken = default)
            => new(await GetIntentAsync(userPrompt, previousState, cancellationToken), ServiceTopic.None);
    }

    private sealed class FixedPackageStateManager : IPackageConversationStateManager
    {
        private readonly PackageConversationState _state;

        public FixedPackageStateManager(PackageConversationState state)
        {
            _state = state;
        }

        public Task<PackageConversationState> BuildStateAsync(string sessionId, string userPrompt, string origin, CancellationToken cancellationToken = default)
            => Task.FromResult(_state);

        public Task<PackageExtractionResult> ExtractCurrentAsync(string userPrompt, CancellationToken cancellationToken = default)
            => Task.FromResult(new PackageExtractionResult());

        public IDisposable PrestartPartyRead(string sessionId, string userPrompt, bool readParty, CancellationToken cancellationToken = default)
            => NoPrestart.Instance;

        private sealed class NoPrestart : IDisposable
        {
            public static readonly NoPrestart Instance = new();

            public void Dispose()
            {
            }
        }

        public async Task<PackageConversationState> BuildStateAsync(string sessionId, string userPrompt, string origin, Task<PackageExtractionResult> currentExtraction, PackageFollowUpPolicy followUpPolicy, bool readParty = true, bool adviseDestination = true, bool readHolidays = true, CancellationToken cancellationToken = default)
        {
            await currentExtraction;
            return _state;
        }
    }

    private sealed class UnusedResortStateManager : IResortConversationStateManager
    {
        public Task<ResortConversationState> BuildStateAsync(string sessionId, string userPrompt, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class UnusedRestaurantMenuStateManager : IRestaurantMenuConversationStateManager
    {
        public Task<RestaurantMenuConversationState> BuildStateAsync(string sessionId, string userPrompt, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}

using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Interfaces;
using MCPClient.API.Intent.Root;
using MCPClient.API.Interfaces;
using MCPClient.API.Services.Diagnostics;
using MCPClient.API.StateManagement.Evaluators;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.Latency;

/// <summary>
/// A real <see cref="ConversationStateManager"/> over a real <see cref="PackageConversationStateManager"/>,
/// with hand-written fakes for the model-backed services (spec 0003 §6).
/// </summary>
public sealed class StateManagerFactory
{
    public StateManagerFactory(
        IIntentService intentService,
        CountingPackageExtractService packageExtract,
        ChatLatencySettings latency,
        IResortConversationStateManager? resortStateManager = null,
        IRestaurantMenuConversationStateManager? menuStateManager = null,
        ITripPartyReader? partyReader = null,
        bool askParty = false,
        TimeSpan? partyTimeout = null,
        IDestinationAdvisor? destinationAdvisor = null,
        bool adviseDestinations = false)
    {
        var party = Options.Create(new TripPartySettings
        {
            Ask = askParty,
            Timeout = partyTimeout ?? new TripPartySettings().Timeout
        });

        Memory = new ConversationStateMemory(new MemoryCache(new MemoryCacheOptions()));
        Timings = new TurnTimings();
        PackageExtract = packageExtract;

        PackageStateManager = new PackageConversationStateManager(
            Memory,
            packageExtract,
            intentService,
            new ConversationStateEvaluator(),
            Timings,
            FixedClock.Instance,
            partyReader,
            party,
            // Spec 0009: the destination advisor is off unless a test turns it on (today's behaviour).
            destinationAdvisor,
            Options.Create(new DestinationAdvisorSettings { Enabled = adviseDestinations }));

        StateManager = new ConversationStateManager(
            Memory,
            intentService,
            PackageStateManager,
            resortStateManager ?? new CountingResortStateManager(),
            menuStateManager ?? new UnusedMenuStateManager(),
            Options.Create(latency),
            Logger,
            Timings,
            FixedClock.Instance,
            party);
    }

    public ConversationStateMemory Memory { get; }

    public TurnTimings Timings { get; }

    public TestLogger<ConversationStateManager> Logger { get; } = new();

    public CountingPackageExtractService PackageExtract { get; }

    public PackageConversationStateManager PackageStateManager { get; }

    public ConversationStateManager StateManager { get; }

    /// <summary>All switches off (today's behaviour), with the named ones turned on.</summary>
    public static ChatLatencySettings Latency(bool speculate = false, bool defer = false, bool skipFollowUp = false) => new()
    {
        ToolCatalogRefreshInterval = TimeSpan.Zero,
        SpeculativePackageExtraction = speculate,
        DeferResortAndMenuExtraction = defer,
        SkipUnusedPackageFollowUp = skipFollowUp
    };

    public const string SessionId = OrchestratorHarness.SessionId;
    public const string Origin = OrchestratorHarness.Origin;
    public const string Prompt = "a beach vacation";
}

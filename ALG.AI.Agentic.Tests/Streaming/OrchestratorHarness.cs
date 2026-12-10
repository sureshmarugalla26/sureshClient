using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Controllers;
using MCPClient.API.Intent.Interfaces;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Interfaces;
using MCPClient.API.Models;
using ChatRequest = ALG.AI.Agentic.Core.DTOs.Chat.ChatRequest;
using MCPClient.API.Services;
using MCPClient.API.Services.Diagnostics;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.Services.Origin;
using MCPClient.API.StateManagement.Evaluators;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ALG.AI.Agentic.Core.Configurations;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// The real AgentOrchestrator, ConversationStateManager and ChatController, wired in-process with
/// hand-written fakes. The tool catalog runs over a <see cref="FakeMcpToolSource"/>; by default it
/// has no tools, so tool discovery returns no tools offline (as with no MCP server configured).
/// Spec 0003's switches are all OFF and the catalog interval is 0 unless <c>latency</c> is passed.
/// </summary>
public sealed class OrchestratorHarness
{
    public const string SessionId = "session-1";
    public const string Origin = "JFK";
    public const string SavedLine = "Conversation memory saved";
    public const string DisconnectLine = "Shelly stream client disconnected";

    public OrchestratorHarness(
        UserIntent intent,
        IReadOnlyList<IReadOnlyList<ChatResponseUpdate>>? scripts = null,
        PackageConversationState? packageState = null,
        Action<int, int>? beforeStreamedUpdate = null,
        ResortConversationState? resortState = null,
        bool invokeFunctions = true,
        ChatLatencySettings? latency = null,
        FakeMcpToolSource? toolSource = null,
        IResortConversationStateManager? resortStateManager = null,
        IRestaurantMenuConversationStateManager? menuStateManager = null,
        IIntentService? intentService = null,
        IPackageParamExtractService? packageExtractService = null,
        McpToolRegistry? toolRegistry = null,
        Func<int, int, CancellationToken, Task>? callDGate = null,
        ConversationStateMemory? memory = null,
        ITripPartyReader? partyReader = null,
        bool askParty = false,
        IPackageAdvisor? advisor = null,
        bool advisorEnabled = false,
        bool partyDiagnosticHeader = false,
        string environmentName = "Local",
        IDestinationAdvisor? destinationAdvisor = null,
        bool adviseDestinations = false,
        ServiceTopic topic = ServiceTopic.None,
        ServiceRedirectSettings? redirect = null,
        bool builtInPii = true,
        OriginSettings? origins = null)
    {
        _partyDiagnosticHeader = partyDiagnosticHeader;
        _environmentName = environmentName;
        _builtInPii = builtInPii;

        // Spec 0014: no settings, no catalogue - origin changes are not recognised (today's routing).
        OriginCatalog = origins is null ? null : new OriginCatalog(origins);

        Inner = new ScriptedChatClient(scripts ?? Array.Empty<IReadOnlyList<ChatResponseUpdate>>(), beforeStreamedUpdate, callDGate);

        // invokeFunctions: false hands the orchestrator the bare scripted client (spec 0002 AC8's
        // fallback). On M.E.AI 10.8.3 the function-invoking client answers a call that has no result
        // in the stream itself, so "a lookup whose result never arrives" needs the bare client.
        IChatClient chatClient = invokeFunctions ? new FunctionInvokingChatClient(Inner) : Inner;

        Memory = memory ?? NewMemory();
        Latency = latency ?? SwitchesOff();
        Timings = new TurnTimings();

        // Spec 0007: asking and the advisor are off unless a test turns them on.
        var party = Options.Create(new TripPartySettings { Ask = askParty });

        _fixedPackageStateManager = packageExtractService is null
            ? new FixedPackageStateManager(packageState ?? new PackageConversationState())
            : null;

        IPackageConversationStateManager packageStateManager = _fixedPackageStateManager is not null
            ? _fixedPackageStateManager
            : new PackageConversationStateManager(
                Memory,
                packageExtractService!,
                new FixedIntentService(intent, topic),
                new ConversationStateEvaluator(),
                Timings,
                ALG.AI.Agentic.Tests.Latency.FixedClock.Instance,
                partyReader,
                party,
                // Spec 0009: the destination advisor is off unless a test turns it on.
                destinationAdvisor,
                Options.Create(new DestinationAdvisorSettings { Enabled = adviseDestinations }),
                OriginCatalog,
                Logger<PackageConversationStateManager>());

        var stateManager = new ConversationStateManager(
            Memory,
            intentService ?? new FixedIntentService(intent, topic),
            packageStateManager,
            resortStateManager ?? new FixedResortStateManager(resortState),
            menuStateManager ?? new FixedRestaurantMenuStateManager(),
            Options.Create(Latency),
            Logger<ConversationStateManager>(),
            Timings,
            ALG.AI.Agentic.Tests.Latency.FixedClock.Instance,
            party,
            // Spec 0013: null keeps the in-code defaults (redirects on).
            redirect is null ? null : Options.Create(redirect),
            // Spec 0013 section 4.6: the same per-request context the controller's gate writes.
            TopicContext,
            OriginCatalog);

        ToolSource = toolSource ?? new FakeMcpToolSource();
        ToolRegistry = toolRegistry ?? new McpToolRegistry(
            ToolSource,
            Options.Create(Latency),
            TimeProvider.System,
            Logger<McpToolRegistry>());

        Orchestrator = new AgentOrchestrator(
            chatClient,
            ToolRegistry,
            Memory,
            stateManager,
            Logger<AgentOrchestrator>(),
            Options.Create(new ArizeSettings()),
            Timings,
            // The real tracing service: with no listener its activities are null, so it records nothing.
            new MCPClient.Services.ArizeTracingService(),
            ALG.AI.Agentic.Tests.Latency.FixedClock.Instance,
            advisor: advisor,
            // No advisor and not enabled: exactly today's orchestrator, built without the advisor options.
            advisorOptions: advisor is null && !advisorEnabled ? null : Options.Create(new PackageAdvisorSettings { Enabled = advisorEnabled }));
    }

    private readonly bool _partyDiagnosticHeader;
    private readonly bool _builtInPii;
    private readonly string _environmentName;
    private readonly FixedPackageStateManager? _fixedPackageStateManager;

    /// <summary>Spec 0013: how often the fixed package state manager's BuildStateAsync ran (0 with a real extract service).</summary>
    public int PackageBuildCalls => _fixedPackageStateManager?.BuildCalls ?? 0;

    /// <summary>Spec 0014: the origin the fixed package state manager last built with.</summary>
    public string? PackageBuildOrigin => _fixedPackageStateManager?.LastOrigin;

    public static ConversationStateMemory NewMemory() => new(new MemoryCache(new MemoryCacheOptions()));

    /// <summary>Spec 0003's harness default: every switch OFF and no catalog caching (today's behaviour).</summary>
    public static ChatLatencySettings SwitchesOff() => new()
    {
        ToolCatalogRefreshInterval = TimeSpan.Zero,
        SpeculativePackageExtraction = false,
        DeferResortAndMenuExtraction = false,
        SkipUnusedPackageFollowUp = false
    };

    public ChatLatencySettings Latency { get; }

    public TurnTimings Timings { get; }

    public FakeMcpToolSource ToolSource { get; }

    public McpToolRegistry ToolRegistry { get; }

    public ScriptedChatClient Inner { get; }

    public ConversationStateMemory Memory { get; }

    /// <summary>Spec 0014: the departure airports, when a test passes OriginSettings; null otherwise.</summary>
    public OriginCatalog? OriginCatalog { get; }

    public AgentOrchestrator Orchestrator { get; }

    public List<LogEntry> Logs { get; } = new();

    public int SavedLines => Logs.Count(l => l.Message.StartsWith(SavedLine, StringComparison.Ordinal));

    public int SavedMessageCount => Memory.Get(SessionId)?.Messages.Count ?? 0;

    public static ChatRequest Request(string? message) => new()
    {
        SessionId = SessionId,
        Origin = Origin,
        Message = message
    };

    public FakeToxicity Toxicity { get; } = new();

    public FakeContentSafety ContentSafety { get; } = new();

    /// <summary>Spec 0013: the Azure Language part of the PII check; the built-in detector runs before it, as in production.</summary>
    public FakePiiDetection Pii { get; } = new();

    /// <summary>Spec 0013 section 4.6: the safety gate's focused topic classifier.</summary>
    public FakeTopicClassifier TopicClassifier { get; } = new();

    /// <summary>Spec 0013 section 4.6: the topic the gate hands to routing, shared by the controller and the state manager.</summary>
    public ServiceTopicContext TopicContext { get; } = new();

    public (ChatController Controller, DefaultHttpContext Context, MemoryStream Body) Controller(CancellationToken requestAborted)
    {
        var context = new DefaultHttpContext { RequestAborted = requestAborted };
        var body = new MemoryStream();
        context.Response.Body = body;

        var controller = new ChatController(
            Orchestrator,
            new NoHttpClientFactory(),
            Options.Create(new MCPServerSettings()),
            Toxicity,
            ContentSafety,
            Logger<ChatController>(),
            Options.Create(new JsonOptions()),
            Options.Create(new TripPartySettings { DiagnosticHeader = _partyDiagnosticHeader }),
            Memory,
            new FixedHostEnvironment(_environmentName),
            // Spec 0013 section 4.6: AddPiiDetection always registers the composite (built-in, then Azure).
            new CompositePiiDetectionService(Pii, Options.Create(new PiiDetectionSettings { BuiltInEnabled = _builtInPii })),
            TopicClassifier,
            TopicContext)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };

        return (controller, context, body);
    }

    public static IReadOnlyList<IReadOnlyList<ChatResponseUpdate>> AnswerScript(params string[] chunks)
    {
        return new IReadOnlyList<ChatResponseUpdate>[]
        {
            chunks.Select(c => new ChatResponseUpdate(ChatRole.Assistant, c) { MessageId = "a1" }).ToList()
        };
    }

    public ILogger<T> Logger<T>() => new RecordingLogger<T>(Logs);

    public sealed record LogEntry(LogLevel Level, string Message, Exception? Exception, string? Category = null);

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        private readonly List<LogEntry> _entries;

        public RecordingLogger(List<LogEntry> entries)
        {
            _entries = entries;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_entries)
            {
                _entries.Add(new LogEntry(logLevel, formatter(state, exception), exception, typeof(T).Name));
            }
        }
    }

    private sealed class FixedIntentService : IIntentService
    {
        private readonly UserIntent _intent;
        private readonly ServiceTopic _topic;

        public FixedIntentService(UserIntent intent, ServiceTopic topic = ServiceTopic.None)
        {
            _intent = intent;
            _topic = topic;
        }

        public Task<UserIntent> GetIntentAsync(string userPrompt, ConversationState? previousState = null, CancellationToken cancellationToken = default)
            => Task.FromResult(_intent);

        // Spec 0013: the scripted intent with the scripted topic.
        public async Task<IntentClassification> ClassifyAsync(string userPrompt, ConversationState? previousState = null, CancellationToken cancellationToken = default)
            => new(await GetIntentAsync(userPrompt, previousState, cancellationToken), _topic);
    }

    private sealed class FixedPackageStateManager : IPackageConversationStateManager
    {
        private readonly PackageConversationState _state;

        private int _buildCalls;

        public FixedPackageStateManager(PackageConversationState state)
        {
            _state = state;
        }

        public int BuildCalls => Volatile.Read(ref _buildCalls);

        /// <summary>Spec 0014: the origin the last build was given (the session origin).</summary>
        public string? LastOrigin { get; private set; }

        public Task<PackageConversationState> BuildStateAsync(string sessionId, string userPrompt, string origin, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _buildCalls);
            LastOrigin = origin;
            return Task.FromResult(_state);
        }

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
            Interlocked.Increment(ref _buildCalls);
            LastOrigin = origin;
            await currentExtraction;
            return _state;
        }
    }

    private sealed class FixedResortStateManager : IResortConversationStateManager
    {
        private readonly ResortConversationState? _state;

        public FixedResortStateManager(ResortConversationState? state)
        {
            _state = state;
        }

        public Task<ResortConversationState> BuildStateAsync(string sessionId, string userPrompt, CancellationToken cancellationToken = default)
            => Task.FromResult(_state ?? new ResortConversationState { SessionId = sessionId });
    }

    private sealed class FixedRestaurantMenuStateManager : IRestaurantMenuConversationStateManager
    {
        public Task<RestaurantMenuConversationState> BuildStateAsync(string sessionId, string userPrompt, CancellationToken cancellationToken = default)
            => Task.FromResult(new RestaurantMenuConversationState { SessionId = sessionId });
    }

    private sealed class FixedHostEnvironment : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public FixedHostEnvironment(string environmentName)
        {
            EnvironmentName = environmentName;
        }

        public string EnvironmentName { get; set; }

        public string ApplicationName { get; set; } = "MCPClient";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    public sealed class FakeToxicity : MCPClient.IToxicityAnalysisService
    {
        private int _calls;

        public MCPClient.ToxicityScores? Scores { get; set; }

        /// <summary>Spec 0013: how often the toxicity check ran.</summary>
        public int Calls => Volatile.Read(ref _calls);

        public Task<MCPClient.ToxicityHealthResult> APIConfigHealth(string? prompt = null) => throw new NotSupportedException();

        public Task<MCPClient.ToxicityScores> GetToxicityScoresAsync(string text)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(Scores!);
        }
    }

    public sealed class FakeContentSafety : MCPClient.IContentSafetyService
    {
        private int _calls;

        public MCPClient.ContentSafetyResult? Result { get; set; }

        /// <summary>Spec 0013: how often the content-safety check ran.</summary>
        public int Calls => Volatile.Read(ref _calls);

        public Task<MCPClient.ContentSafetyResult> AnalyzeTextAsync(string text)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(Result!);
        }
    }

    /// <summary>Spec 0013: the PII check, with a scripted result and a call count.</summary>
    public sealed class FakePiiDetection : IPiiDetectionService
    {
        private int _calls;

        public bool Result { get; set; }

        /// <summary>
        /// When set, the check cancels this source inside the call and then throws, as a caller cancel
        /// mid-check does. (Cancelled beforehand, the stream route would throw before its try.)
        /// </summary>
        public CancellationTokenSource? CancelDuringCheck { get; set; }

        public int Calls => Volatile.Read(ref _calls);

        public Task<bool> ContainsPiiAsync(string text, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);

            if (CancelDuringCheck is not null)
            {
                CancelDuringCheck.Cancel();

                // Through the token the controller passed, so a check given CancellationToken.None would
                // not throw and the test would see the agent run.
                cancellationToken.ThrowIfCancellationRequested();
            }

            return Task.FromResult(Result);
        }
    }

    /// <summary>Spec 0013 section 4.6: the focused topic classifier, with a scripted topic (or failure), a call count and an optional cancel.</summary>
    public sealed class FakeTopicClassifier : IServiceTopicClassifier
    {
        private int _calls;

        /// <summary>The topic it reports; null is the classifier's failure result (timeout, error, bad JSON).</summary>
        public ServiceTopic? Result { get; set; } = ServiceTopic.None;

        public int Calls => Volatile.Read(ref _calls);

        public Task<ServiceTopic?> ClassifyAsync(string message, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(Result);
        }
    }

    private sealed class NoHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}

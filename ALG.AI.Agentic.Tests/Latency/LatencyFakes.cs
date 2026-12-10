using MCPClient.API.Intent.Interfaces;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Interfaces;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;
using ALG.AI.Agentic.Tests.Streaming;

namespace ALG.AI.Agentic.Tests.Latency;

/// <summary>Intent fake: optionally waits on a gate (with a test timeout) before answering.</summary>
public sealed class GatedIntentService : IIntentService
{
    private readonly Func<UserIntent> _intent;
    private readonly Task? _gate;
    private readonly TimeSpan _timeout;

    public GatedIntentService(UserIntent intent, Task? gate = null, TimeSpan? timeout = null)
        : this(() => intent, gate, timeout)
    {
    }

    public GatedIntentService(Func<UserIntent> intent, Task? gate = null, TimeSpan? timeout = null)
    {
        _intent = intent;
        _gate = gate;
        _timeout = timeout ?? TimeSpan.FromSeconds(5);
    }

    /// <summary>Appends "intent-completed" when it answers.</summary>
    public List<string>? Order { get; init; }

    private int _calls;

    /// <summary>How many times the classifier was asked (test-only; read as a delta).</summary>
    public int Calls => Volatile.Read(ref _calls);

    public async Task<UserIntent> GetIntentAsync(string userPrompt, ConversationState? previousState = null, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);

        if (_gate is not null)
        {
            await _gate.WaitAsync(_timeout, cancellationToken);
        }

        var intent = _intent();
        if (Order is not null)
        {
            lock (Order)
            {
                Order.Add("intent-completed");
            }
        }

        return intent;
    }

    // Spec 0013: through GetIntentAsync, so the gate still applies; this fake reports no topic.
    public async Task<IntentClassification> ClassifyAsync(string userPrompt, ConversationState? previousState = null, CancellationToken cancellationToken = default)
        => new(await GetIntentAsync(userPrompt, previousState, cancellationToken), ServiceTopic.None);
}

/// <summary>
/// Package extract-service fake (calls B and C): counts calls, signals when call B starts, can hold
/// call B on a gate, and merges like the real extractor (a non-empty current value wins).
/// </summary>
public sealed class CountingPackageExtractService : IPackageParamExtractService
{
    private readonly Func<PackageExtractionResult> _current;
    private readonly Func<PackageExtractionResult, string>? _followUp;
    private int _extractCalls;
    private int _followUpCalls;

    /// <param name="current">Call B's result.</param>
    /// <param name="followUp">Scripts call C's raw output per merged context; <see cref="FollowUpText"/> when null.</param>
    public CountingPackageExtractService(
        Func<PackageExtractionResult> current,
        Func<PackageExtractionResult, string>? followUp = null)
    {
        _current = current;
        _followUp = followUp;
    }

    public const string FollowUpText = "Where would you like to go?";

    /// <summary>Completed (on the calling thread) when call B starts.</summary>
    public TaskCompletionSource ExtractStarted { get; } = new();

    /// <summary>When set, call B waits for it (ignoring cancellation) before returning.</summary>
    public Task? ExtractGate { get; init; }

    /// <summary>The token call B received.</summary>
    public CancellationToken ExtractToken { get; private set; }

    /// <summary>Appends "extract-started" when call B starts.</summary>
    public List<string>? Order { get; init; }

    public int ExtractCalls => Volatile.Read(ref _extractCalls);

    public int FollowUpCalls => Volatile.Read(ref _followUpCalls);

    public async Task<PackageExtractionResult> ExtractCurrentParametersAsync(string userPrompt, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _extractCalls);
        ExtractToken = cancellationToken;
        if (Order is not null)
        {
            lock (Order)
            {
                Order.Add("extract-started");
            }
        }

        ExtractStarted.TrySetResult();

        if (ExtractGate is not null)
        {
            await ExtractGate;
        }

        return _current();
    }

    public PackageExtractionResult MergeContext(PackageExtractionResult existing, PackageExtractionResult current) => new()
    {
        OriginCode = Pick(current.OriginCode, existing.OriginCode),
        OriginName = Pick(current.OriginName, existing.OriginName),
        DestinationCode = Pick(current.DestinationCode, existing.DestinationCode),
        DestinationName = Pick(current.DestinationName, existing.DestinationName),
        Month = Pick(current.Month, existing.Month),
        DepartureDate = Pick(current.DepartureDate, existing.DepartureDate),
        ReturnDate = Pick(current.ReturnDate, existing.ReturnDate),
        Nights = Pick(current.Nights, existing.Nights),
        MinPrice = Pick(current.MinPrice, existing.MinPrice),
        MaximumPrice = Pick(current.MaximumPrice, existing.MaximumPrice),
        MinHotelRating = Pick(current.MinHotelRating, existing.MinHotelRating),
        MaxHotelRating = Pick(current.MaxHotelRating, existing.MaxHotelRating),
        HotelName = Pick(current.HotelName, existing.HotelName),
        HotelThemes = Pick(current.HotelThemes, existing.HotelThemes),
        Amenities = Pick(current.Amenities, existing.Amenities),
        Activities = Pick(current.Activities, existing.Activities)
    };

    /// <summary>When set, call C answers through it (to hold it on a gate or fail it); otherwise as scripted.</summary>
    public Func<PackageExtractionResult, CancellationToken, Task<string>>? FollowUpAsync { get; init; }

    public Task<string> GenerateFollowUpAsync(string userPrompt, PackageExtractionResult mergedContext, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _followUpCalls);
        return FollowUpAsync?.Invoke(mergedContext, cancellationToken)
            ?? Task.FromResult(_followUp?.Invoke(mergedContext) ?? FollowUpText);
    }

    public Task<PackageExtractionResult> ExtractAsync(string userPrompt, PackageExtractionResult? previousContext = null, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("The state manager uses the split members.");

    public Task<string> GetExplorePackagesSummary(string message, string packagesResponse, string exploreInput)
        => throw new NotSupportedException();

    public Task<ExploreSummary> GetExploreGeneralSummaryWithFollowUpQuestions(string message, string packagesResponse, string exploreInput, string packageData, bool isPackagesExist)
        => throw new NotSupportedException();

    private static string? Pick(string? current, string? existing) =>
        string.IsNullOrWhiteSpace(current) ? existing : current;

    /// <summary>A ready extraction with four filled arguments once the request origin is seeded.</summary>
    public static PackageExtractionResult Ready() => new()
    {
        DestinationCode = "CUN",
        DestinationName = "Cancun",
        Month = "December",
        Nights = "5"
    };
}

/// <summary>
/// Resort state-manager fake backed by a <see cref="TaskCompletionSource{TResult}"/> created
/// WITHOUT <see cref="TaskCreationOptions.RunContinuationsAsynchronously"/>, so the deferred
/// continuation runs inline on the thread that completes it (spec 0003 AC18(a)).
/// </summary>
public sealed class GatedResortStateManager : IResortConversationStateManager
{
    public TaskCompletionSource<ResortConversationState> Completion { get; } = new();

    public int Calls { get; private set; }

    public CancellationToken Token { get; private set; }

    public Task<ResortConversationState> BuildStateAsync(string sessionId, string userPrompt, CancellationToken cancellationToken = default)
    {
        Calls++;
        Token = cancellationToken;
        return Completion.Task;
    }
}

/// <summary>Resort extract-service fake that waits on a gate (observing the token) and records its outcome.</summary>
public sealed class GatedResortExtractService : IResortParamExtractService
{
    public TaskCompletionSource<ResortExtractionResult> Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>"deferred-completed" / "deferred-faulted" / "deferred-cancelled", appended when it ends.</summary>
    public List<string> Order { get; } = new();

    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>When set, a cancelled extraction waits for it before ending in its cancellation.</summary>
    public Task? HoldCancellation { get; init; }

    public async Task<ResortExtractionResult> ExtractAsync(string userPrompt, ResortExtractionResult? previousContext = null, CancellationToken cancellationToken = default)
    {
        Started.TrySetResult();
        try
        {
            var result = await Gate.Task.WaitAsync(cancellationToken);
            Add("deferred-completed");
            return result;
        }
        catch (OperationCanceledException)
        {
            if (HoldCancellation is not null)
            {
                await HoldCancellation;
            }

            Add("deferred-cancelled");
            throw;
        }
        catch
        {
            Add("deferred-faulted");
            throw;
        }
    }

    public void Add(string entry)
    {
        lock (Order)
        {
            Order.Add(entry);
        }
    }
}

/// <summary>Menu extract-service fake that waits on a gate.</summary>
public sealed class GatedMenuExtractService : IRestaurantMenuParamExtractService
{
    public TaskCompletionSource<RestaurantMenuExtractionResult> Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<RestaurantMenuExtractionResult> ExtractAsync(string userPrompt, RestaurantMenuExtractionResult? previousContext = null, CancellationToken cancellationToken = default)
        => Gate.Task.WaitAsync(cancellationToken);
}

/// <summary>Counts resort extractions and returns a fixed state.</summary>
public sealed class CountingResortStateManager : IResortConversationStateManager
{
    public int Calls { get; private set; }

    public Task<ResortConversationState> BuildStateAsync(string sessionId, string userPrompt, CancellationToken cancellationToken = default)
    {
        Calls++;
        return Task.FromResult(new ResortConversationState { SessionId = sessionId, HotelName = "Counted" });
    }
}

public sealed class UnusedMenuStateManager : IRestaurantMenuConversationStateManager
{
    public Task<RestaurantMenuConversationState> BuildStateAsync(string sessionId, string userPrompt, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
}

/// <summary>
/// Spec 0003 AC18's recorder: a <see cref="RecordingChatEventSink"/> whose step calls (and
/// <c>DeltaAsync</c>, which can start the <c>answer</c> step) go through an
/// <see cref="Interlocked"/> in-step-call counter that records its maximum.
/// </summary>
public sealed class CountingStepSink : IChatEventSink
{
    private int _inStepCall;
    private int _maxInStepCall;

    public CountingStepSink(RecordingChatEventSink inner)
    {
        Inner = inner;
    }

    public RecordingChatEventSink Inner { get; }

    public int MaxConcurrentStepCalls => Volatile.Read(ref _maxInStepCall);

    public bool IsStreaming => Inner.IsStreaming;

    public bool HasSentDelta => Inner.HasSentDelta;

    public bool IsFaulted => Inner.IsFaulted;

    public IReadOnlyList<ChatStep> Steps => Inner.Steps;

    public Task StatusAsync(string step, string? tool, CancellationToken cancellationToken) => Inner.StatusAsync(step, tool, cancellationToken);

    public Task DeltaAsync(string text, CancellationToken cancellationToken) => Counted(() => Inner.DeltaAsync(text, cancellationToken));

    public Task AnswerStartingAsync(CancellationToken cancellationToken) => Counted(() => Inner.AnswerStartingAsync(cancellationToken));

    public Task EventAsync(string name, object payload, CancellationToken cancellationToken) => Inner.EventAsync(name, payload, cancellationToken);

    public Task CompleteAsync(string name, object payload, CancellationToken cancellationToken) => Inner.CompleteAsync(name, payload, cancellationToken);

    public Task StepStartedAsync(string id, string kind, ChatStepDetail? detail, CancellationToken cancellationToken) =>
        Counted(() => Inner.StepStartedAsync(id, kind, detail, cancellationToken));

    public Task StepCompletedAsync(string id, ChatStepDetail? detail, CancellationToken cancellationToken) =>
        Counted(() => Inner.StepCompletedAsync(id, detail, cancellationToken));

    public Task CompleteOpenStepsAsync(CancellationToken cancellationToken) =>
        Counted(() => Inner.CompleteOpenStepsAsync(cancellationToken));

    private async Task Counted(Func<Task> call)
    {
        var current = Interlocked.Increment(ref _inStepCall);
        int seen;
        do
        {
            seen = Volatile.Read(ref _maxInStepCall);
        }
        while (current > seen && Interlocked.CompareExchange(ref _maxInStepCall, current, seen) != seen);

        try
        {
            await call();
        }
        finally
        {
            Interlocked.Decrement(ref _inStepCall);
        }
    }
}

/// <summary>Bounded waits for an observable sync point (never a fixed sleep).</summary>
public static class Eventually
{
    public static async Task TrueAsync(Func<bool> condition, string what, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Timed out waiting for: {what}");
            }

            await Task.Delay(5);
        }
    }
}

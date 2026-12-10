using MCPClient.API.Interfaces;
using MCPClient.API.Intent.Root;
using MCPClient.API.Services.Streaming;

namespace MCPClient.API.Services;

/// <summary>
/// Finishes a deferred Resort/RestaurantMenu extraction (spec 0003 C3) on the turn's own flow, so
/// <c>AgentOrchestrator</c> does not grow. Both methods are no-ops unless
/// <see cref="ConversationStateBuild.IsDeferred"/> is true.
/// </summary>
public static class DeferredExtractionRunner
{
    /// <summary>
    /// Success path: awaits the deferred extraction (its exception propagates, D5), then sends spec
    /// 0002's <c>tripDetails</c> <c>done</c> built from the state at this point.
    /// </summary>
    public static async Task CompleteAsync(ConversationStateBuild build, IChatEventSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(sink);

        if (!build.IsDeferred)
        {
            return;
        }

        await build.DeferredExtraction;

        var state = build.State;

        await sink.StepCompletedAsync(
            ChatStepKinds.TripDetailsId,
            ChatStepDetails.Trip(state.Intent, state.PackageState, state.ResortState),
            cancellationToken);
    }

    /// <summary>
    /// Failure path: waits for the deferred extraction so its state writes finish before the turn
    /// ends, and swallows its exception (logged as a Warning unless it is a cancellation). Never throws.
    /// </summary>
    public static async Task ObserveAfterFailureAsync(ConversationStateBuild build, ILogger logger, string sessionId)
    {
        if (build is null || !build.IsDeferred)
        {
            return;
        }

        try
        {
            await build.DeferredExtraction;
        }
        catch (OperationCanceledException)
        {
            // The turn was cancelled; nothing to report.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Deferred extraction failed after the turn failed. SessionId={SessionId}", LogSafe.Clean(sessionId));
        }
    }
}

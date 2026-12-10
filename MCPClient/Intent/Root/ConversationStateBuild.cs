namespace MCPClient.API.Intent.Root;

/// <summary>
/// The result of <c>IConversationStateManager.BuildStateAsync</c> (spec 0003 C3).
/// <paramref name="IsDeferred"/> is true iff the Resort/RestaurantMenu extraction was started
/// deferred; then <paramref name="DeferredExtraction"/> assigns its state when it completes and must
/// be awaited before the turn ends. Otherwise <paramref name="DeferredExtraction"/> is
/// <see cref="Task.CompletedTask"/>.
/// <paramref name="OfferStartNewTrip"/> and <paramref name="OfferBridge"/> (spec 0010) are per turn and
/// never stored: the response adds a [Start a new trip] chip, and a carried General turn gets the trip
/// context and a closing.
/// </summary>
public sealed record ConversationStateBuild(
    ConversationState State,
    Task DeferredExtraction,
    bool IsDeferred,
    bool OfferStartNewTrip = false,
    bool OfferBridge = false);

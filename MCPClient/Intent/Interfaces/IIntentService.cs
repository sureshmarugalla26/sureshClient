namespace MCPClient.API.Intent.Interfaces;

using MCPClient.API.Intent.Root;
using MCPClient.API.Intent.Models;

public interface IIntentService
{
    Task<UserIntent> GetIntentAsync(
        string userPrompt,
        ConversationState? previousState = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Spec 0013: the intent and the service topic, from one classifier call. Never returns
    /// <see cref="UserIntent.ServiceRedirect"/>: only routing produces it.
    /// </summary>
    Task<IntentClassification> ClassifyAsync(
        string userPrompt,
        ConversationState? previousState = null,
        CancellationToken cancellationToken = default);
}

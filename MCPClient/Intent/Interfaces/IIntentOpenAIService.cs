
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;

namespace MCPClient.API.Intent.Interfaces;

public interface IIntentOpenAIService
{
    Task<IntentResult?> DetectIntentAsync(
    string userPrompt,
    ConversationState? previousState = null,
    CancellationToken cancellationToken = default);

    
}
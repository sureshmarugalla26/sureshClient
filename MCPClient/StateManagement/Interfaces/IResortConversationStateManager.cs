using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Interfaces;

public interface IResortConversationStateManager
{
    Task<ResortConversationState> BuildStateAsync(
        string sessionId,
        string userPrompt,
        CancellationToken cancellationToken = default);
}
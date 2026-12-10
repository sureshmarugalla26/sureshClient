using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Interfaces;

public interface IRestaurantMenuConversationStateManager
{
    Task<RestaurantMenuConversationState> BuildStateAsync(
        string sessionId,
        string userPrompt,
        CancellationToken cancellationToken = default);
}
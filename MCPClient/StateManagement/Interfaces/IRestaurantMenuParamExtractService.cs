using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Interfaces;

public interface IRestaurantMenuParamExtractService
{
    Task<RestaurantMenuExtractionResult> ExtractAsync(
        string userPrompt,
        RestaurantMenuExtractionResult? previousContext = null,
        CancellationToken cancellationToken = default);
}
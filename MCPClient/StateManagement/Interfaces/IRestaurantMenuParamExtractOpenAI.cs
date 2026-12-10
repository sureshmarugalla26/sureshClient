using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Interfaces;

public interface IRestaurantMenuParamExtractOpenAI
{
    Task<RestaurantMenuExtractionResult> ExtractRestaurantMenuParametersAsync(
        string userPrompt,
        RestaurantMenuExtractionResult? previousContext = null,
        CancellationToken cancellationToken = default);
}
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Services;

public class RestaurantMenuParamExtractService
    : IRestaurantMenuParamExtractService
{
    private readonly IRestaurantMenuParamExtractOpenAI _openAIService;

    public RestaurantMenuParamExtractService(
        IRestaurantMenuParamExtractOpenAI openAIService)
    {
        _openAIService = openAIService;
    }

    public async Task<RestaurantMenuExtractionResult> ExtractAsync(
        string userPrompt,
        RestaurantMenuExtractionResult? previousContext = null,
        CancellationToken cancellationToken = default)
    {
        return await _openAIService
            .ExtractRestaurantMenuParametersAsync(
                userPrompt,
                previousContext,
                cancellationToken);
    }
}
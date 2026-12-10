using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Services;

public class ResortParamExtractService : IResortParamExtractService
{
    private readonly IResortParamExtractOpenAI _openAIService;

    public ResortParamExtractService(
        IResortParamExtractOpenAI openAIService)
    {
        _openAIService = openAIService;
    }

    public async Task<ResortExtractionResult> ExtractAsync(
        string userPrompt,
        ResortExtractionResult? previousContext = null,
        CancellationToken cancellationToken = default)
    {
        return await _openAIService.ExtractResortParametersAsync(
            userPrompt,
            previousContext,
            cancellationToken);
    }
}
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Interfaces;

public interface IResortParamExtractOpenAI
{
    Task<ResortExtractionResult> ExtractResortParametersAsync(
        string userPrompt,
        ResortExtractionResult? previousContext = null,
        CancellationToken cancellationToken = default);
}
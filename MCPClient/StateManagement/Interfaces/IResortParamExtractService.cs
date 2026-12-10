using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Interfaces;

public interface IResortParamExtractService
{
    Task<ResortExtractionResult> ExtractAsync(
        string userPrompt,
        ResortExtractionResult? previousContext = null,
        CancellationToken cancellationToken = default);
}
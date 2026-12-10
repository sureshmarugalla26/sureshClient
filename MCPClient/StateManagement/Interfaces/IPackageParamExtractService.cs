using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Chat;

namespace MCPClient.API.StateManagement.Interfaces;
public interface IPackageParamExtractService
    {
        Task<PackageExtractionResult> ExtractAsync(string userPrompt, PackageExtractionResult? previousContext = null, CancellationToken cancellationToken = default);
        Task<string> GetExplorePackagesSummary(string message, string packagesResponse, string exploreInput);
        Task<ExploreSummary> GetExploreGeneralSummaryWithFollowUpQuestions(string message, string packagesResponse, string exploreInput, string packageData, bool isPackagesExist);
        Task<PackageExtractionResult> ExtractCurrentParametersAsync(string userPrompt, CancellationToken cancellationToken = default);
        PackageExtractionResult MergeContext(PackageExtractionResult existing, PackageExtractionResult current);
        Task<string> GenerateFollowUpAsync(string userPrompt, PackageExtractionResult mergedContext, CancellationToken cancellationToken = default);
    }
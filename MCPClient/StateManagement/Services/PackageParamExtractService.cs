
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Chat;

namespace MCPClient.API.StateManagement.Services;

public class PackageParamExtractService : IPackageParamExtractService
{
    
       private readonly IPackageParamExtractOpenAI _packageExtractOpenAIService;

        public PackageParamExtractService(IPackageParamExtractOpenAI packageExtractOpenAIService)
        {
            _packageExtractOpenAIService = packageExtractOpenAIService;
        }


        public async Task<PackageExtractionResult> ExtractAsync(string userPrompt, PackageExtractionResult? previousContext = null, CancellationToken cancellationToken = default)
        {
            var result = await _packageExtractOpenAIService.ExtractPackageParametersAsync(userPrompt, previousContext, cancellationToken);

            return result;
        }

        public Task<PackageExtractionResult> ExtractCurrentParametersAsync(string userPrompt, CancellationToken cancellationToken = default)
        {
            return _packageExtractOpenAIService.ExtractCurrentParametersAsync(userPrompt, cancellationToken);
        }

        public PackageExtractionResult MergeContext(PackageExtractionResult existing, PackageExtractionResult current)
        {
            return _packageExtractOpenAIService.MergeContext(existing, current);
        }

        public Task<string> GenerateFollowUpAsync(string userPrompt, PackageExtractionResult mergedContext, CancellationToken cancellationToken = default)
        {
            return _packageExtractOpenAIService.GenerateFollowUpAsync(userPrompt, mergedContext, cancellationToken);
        }

        public async Task<string> GetExplorePackagesSummary(string message, string packagesResponse, string exploreInput)
        {
            var packages = await _packageExtractOpenAIService.GetExplorePackagesSummary(message, packagesResponse, exploreInput);
            return packages;
        }


        public async Task<ExploreSummary> GetExploreGeneralSummaryWithFollowUpQuestions(string message, string packagesResponse, string exploreInput,string packageData,bool isPackagesExist)
        {
            var packages = await _packageExtractOpenAIService.GetExploreGeneralSummaryWithFollowUpQuestions(message, packagesResponse, exploreInput,packageData, isPackagesExist);
            return packages;
        }
    
}

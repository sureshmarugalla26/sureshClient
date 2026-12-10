
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Chat;

using MCPClient.API.StateManagement.Services;
namespace MCPClient.API.StateManagement.Interfaces;

public interface IPackageParamExtractOpenAI
{
        Task<PackageExtractionResult> ExtractPackageParametersAsync(string userPrompt, PackageExtractionResult? previousContext = null, CancellationToken cancellationToken = default);
        Task<string> GetExplorePackagesSummary(string message, string packagesResponse, string exploreInput);

        Task<ExploreSummary> GetExploreGeneralSummaryWithFollowUpQuestions(string message, string packagesResponse, string exploreInput, string packageData,bool isPackagesExist);

        // Spec 0003: the three parts of ExtractPackageParametersAsync, so call C can be skipped
        // and call B can start before the intent is known.

        /// <summary>Call B: extracts the parameters in <paramref name="userPrompt"/> alone (no previous context).</summary>
        Task<PackageExtractionResult> ExtractCurrentParametersAsync(string userPrompt, CancellationToken cancellationToken = default);

        /// <summary>Merges <paramref name="current"/> over <paramref name="existing"/>: a non-empty current value wins.</summary>
        PackageExtractionResult MergeContext(PackageExtractionResult existing, PackageExtractionResult current);

        /// <summary>Call C: the follow-up question / assistant text for the merged context.</summary>
        Task<string> GenerateFollowUpAsync(string userPrompt, PackageExtractionResult mergedContext, CancellationToken cancellationToken = default);

}


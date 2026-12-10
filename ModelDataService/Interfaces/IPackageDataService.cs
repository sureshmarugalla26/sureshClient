using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Chat;
using ALG.AI.Agentic.Core.DTOs.Packages;

namespace ModelDataService.Interfaces
{
    public interface IPackageDataService
    {
        Task<ICollection<Package>> GetSuggestionPackages(
            ChatRequest request,
            ChatInputs chatInputs);
    }
}

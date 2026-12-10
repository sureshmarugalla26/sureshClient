using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Chat;
using ALG.AI.Agentic.Core.DTOs.Packages;
using System.Data;

namespace ModelDataService.Interfaces
{
    public interface IPackageDataRepository
    {
        Task<ICollection<Package>> GetSuggestionPackages(
            ChatRequest request,
            ChatInputs inputs);

        Task<ICollection<Excursion>> GetExcursions(
            DataTable dt,
            string excursionName = "");
    }
}

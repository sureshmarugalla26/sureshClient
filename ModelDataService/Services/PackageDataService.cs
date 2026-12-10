using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Chat;
using ALG.AI.Agentic.Core.DTOs.Packages;
using ModelDataService.Interfaces;

namespace ModelDataService.Services
{
    public sealed class PackageDataService : IPackageDataService
    {
        private readonly IPackageDataRepository _packageDataRepository;

        public PackageDataService(
            IPackageDataRepository packageDataRepository)
        {
            _packageDataRepository = packageDataRepository;
        }

        public async Task<ICollection<Package>> GetSuggestionPackages(
            ChatRequest request,
            ChatInputs chatInputs)
        {
            return await _packageDataRepository.GetSuggestionPackages(
                request,
                chatInputs);
        }
    }
}

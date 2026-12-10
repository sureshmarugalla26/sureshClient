using ModelDataService.Interfaces;

namespace ModelDataService.Services
{
    public sealed class ResortShellyImageDataService : IResortShellyImageDataService
    {
        private readonly IResortShellyImageDataRepository _repository;
        public ResortShellyImageDataService(IResortShellyImageDataRepository repository)
        {
            _repository = repository;
        }
        public async Task<string?> GetSchemaJsonAsync(string hotelCode, string destinationCode, CancellationToken cancellationToken = default)
        {
            return await _repository.GetSchemaJsonAsync(hotelCode, destinationCode, cancellationToken);
        }
    }
}

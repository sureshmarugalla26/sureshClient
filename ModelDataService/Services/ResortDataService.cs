using Microsoft.Extensions.Logging;
using ModelDataService.Interfaces;


namespace ModelDataService.Services
{
    public sealed class ResortDataService : IResortDataService
    {
        private readonly IResortDataRepository _repository;
        private readonly ILogger<ResortDataService> _logger;

        public ResortDataService(
            IResortDataRepository repository,
            ILogger<ResortDataService> logger)
        {
            _repository = repository;
            _logger = logger;
        }

        public async Task<ResortInfo?> GetResortAsync(
            string hotelCode,
            string? destinationCode,
            CancellationToken cancellationToken = default)
        {
            _logger.LogInformation(
                "Retrieving resort data. " +
                "HotelCode={HotelCode}, DestinationCode={DestinationCode}",
                hotelCode,
                destinationCode);

            return await _repository.GetResortAsync(
                hotelCode,
                destinationCode,
                cancellationToken);
        }
    }
}
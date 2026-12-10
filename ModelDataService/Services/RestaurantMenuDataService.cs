using Microsoft.Extensions.Logging;
using ModelDataService.Interfaces;
using ModelDataService.ModelEntities.RestaurantMenu;

namespace ModelDataService.Services
{
    public sealed class RestaurantMenuDataService : IRestaurantMenuDataService
    {
        private readonly IRestaurantMenuDataRepository _repository;
        private readonly ILogger<RestaurantMenuDataService> _logger;

        public RestaurantMenuDataService(IRestaurantMenuDataRepository repository, ILogger<RestaurantMenuDataService> logger)
        {
            _repository = repository;
            _logger = logger;
        }
        public async Task<HotelMenuData?> GetRestaurantMenuAsync(string hotelCode, string destinationCode, CancellationToken cancellationToken = default)
        {
            _logger.LogInformation("Reading RestaurantMenu. HotelCode={HotelCode}, DestinationCode={DestinationCode}", hotelCode, destinationCode);
            return await _repository.GetRestaurantMenuAsync(hotelCode, destinationCode, cancellationToken);
        }
    }
}

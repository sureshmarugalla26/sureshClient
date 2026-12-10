
using Azure.Storage.Blobs;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ModelDataService.Interfaces;
using ModelDataService.ModelEntities.RestaurantMenu;
using ModelDataService.Settings;
using System.Text.Json;

namespace ModelDataService.Repositories
{
    public sealed class RestaurantMenuDataRepository : IRestaurantMenuDataRepository
    {
        private readonly BlobContainerClient _containerClient;
        private readonly IConfiguration _configuration;
        private readonly ILogger<RestaurantMenuDataRepository> _logger;
        private readonly IMemoryCache _cache;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public RestaurantMenuDataRepository(
            IConfiguration configuration,
            ILogger<RestaurantMenuDataRepository> logger,
            IMemoryCache cache)
        {
            _configuration = configuration;
            _logger = logger;
            _cache = cache;

            var connectionString =
                _configuration["ConnectionString:AzureBlobStorage"];

            var containerName =
                _configuration["AzureStorage:ContainerName"];

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "ConnectionString:AzureBlobStorage is not configured.");
            }

            if (string.IsNullOrWhiteSpace(containerName))
            {
                throw new InvalidOperationException(
                    "AzureStorage:ContainerName is not configured.");
            }

            var serviceClient =
                new BlobServiceClient(connectionString);

            _containerClient =
                serviceClient.GetBlobContainerClient(containerName);
        }

        public async Task<HotelMenuData?> GetRestaurantMenuAsync(
            string hotelCode,
            string destinationCode,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(hotelCode);
            ArgumentException.ThrowIfNullOrWhiteSpace(destinationCode);

            hotelCode = hotelCode.Trim();
            destinationCode = destinationCode.Trim();

            _logger.LogInformation(
                "Getting RestaurantMenu. HotelCode={HotelCode}, DestinationCode={DestinationCode}",
                hotelCode,
                destinationCode);

            var cacheKey =
                BuildRestaurantMenuCacheKey(
                    hotelCode,
                    destinationCode);

            if (_cache.TryGetValue(
                cacheKey,
                out HotelMenuData? cachedMenu))
            {
                _logger.LogInformation(
                    "Restaurant menu found in cache. HotelCode={HotelCode}, DestinationCode={DestinationCode}",
                    hotelCode,
                    destinationCode);

                return cachedMenu;
            }

            var restaurantMenuFolder =
                _configuration["AzureStorage:RestaurantMenu"];

            if (string.IsNullOrWhiteSpace(restaurantMenuFolder))
            {
                throw new InvalidOperationException(
                    "AzureStorage:RestaurantMenu is not configured.");
            }

            var blobName =
                $"{restaurantMenuFolder.TrimEnd('/')}/{hotelCode}_{destinationCode}.json";

            _logger.LogInformation(
                "Searching Azure Blob for RestaurantMenu. Blob={BlobName}",
                blobName);

            var blobClient =
                _containerClient.GetBlobClient(blobName);

            if (!await blobClient.ExistsAsync(cancellationToken))
            {
                _logger.LogWarning(
                    "Restaurant menu blob not found. HotelCode={HotelCode}, DestinationCode={DestinationCode}, Blob={BlobName}",
                    hotelCode,
                    destinationCode,
                    blobName);

                return null;
            }

            try
            {
                await using var stream =
                    await blobClient.OpenReadAsync(
                        cancellationToken: cancellationToken);

                var restaurantMenu =
                    await JsonSerializer.DeserializeAsync<HotelMenuData>(
                        stream,
                        JsonOptions,
                        cancellationToken);

                if (restaurantMenu is null)
                {
                    _logger.LogWarning(
                        "Restaurant menu JSON deserialized to null. Blob={BlobName}",
                        blobName);

                    return null;
                }

                SetRestaurantMenuCache(
                    cacheKey,
                    restaurantMenu);

                _logger.LogInformation(
                    "Restaurant menu found in Azure Blob and cached. HotelCode={HotelCode}, DestinationCode={DestinationCode}, Blob={BlobName}",
                    hotelCode,
                    destinationCode,
                    blobName);

                return restaurantMenu;
            }
            catch (JsonException ex)
            {
                _logger.LogError(
                    ex,
                    "Invalid RestaurantMenu JSON in blob {BlobName}",
                    blobName);

                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Failed to read RestaurantMenu blob {BlobName}",
                    blobName);

                throw;
            }
        }

        private void SetRestaurantMenuCache(
            string cacheKey,
            HotelMenuData restaurantMenu)
        {
            _cache.Set(
                cacheKey,
                restaurantMenu,
                TimeSpan.FromMinutes(10));
        }

        private static string BuildRestaurantMenuCacheKey(
            string hotelCode,
            string destinationCode)
        {
            return $"{CacheKeys.RestaurantMenuPrefix}:{hotelCode}:{destinationCode}";
        }
    }
}
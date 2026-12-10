using Azure.Storage.Blobs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelDataService.Configurations;
using ModelDataService.Interfaces;

namespace ModelDataService.Repositories
{
    public sealed class ResortShellyImageDataRepository : IResortShellyImageDataRepository
    {
        private readonly BlobContainerClient _containerClient;
        private readonly ConnectionStringSettings _connectionSettings;
        private readonly AzureStorageSettings _azureStorageSettings;
        private readonly ILogger<ResortShellyImageDataRepository> _logger;
        private readonly string _hotelImageSchema;
        public ResortShellyImageDataRepository(IOptions<ConnectionStringSettings> connectionSettings, IOptions<AzureStorageSettings> azureStorageSettings, ILogger<ResortShellyImageDataRepository> logger)
        {
            _connectionSettings = connectionSettings.Value;
            _azureStorageSettings = azureStorageSettings.Value;
            _logger = logger;
            var connectionString = _connectionSettings.AzureBlobStorage;
            var containerName = _azureStorageSettings.ContainerName;
            _hotelImageSchema = _azureStorageSettings.HotelImageSchema;
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException("Azure Blob Storage connection string is not configured.");
            }
            if (string.IsNullOrWhiteSpace(containerName))
            {
                throw new InvalidOperationException("Azure Storage container name is not configured.");
            }
            if (string.IsNullOrWhiteSpace(_hotelImageSchema))
            {
                throw new InvalidOperationException("Azure Storage hotel image schema path is not configured.");
            }
            var serviceClient = new BlobServiceClient(connectionString);
            _containerClient = serviceClient.GetBlobContainerClient(containerName);
        }
        public async Task<string?> GetSchemaJsonAsync(string hotelCode, string destinationCode, CancellationToken cancellationToken = default)
        {
            try
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(hotelCode);
                ArgumentException.ThrowIfNullOrWhiteSpace(destinationCode);
                hotelCode = hotelCode.Trim();
                destinationCode = destinationCode.Trim();
                _logger.LogInformation("Getting HotelImageSchema. HotelCode={HotelCode}, DestinationCode={DestinationCode}", hotelCode, destinationCode);
                var blobName = $"{_hotelImageSchema.TrimEnd('/')}/{destinationCode}/{hotelCode}/{destinationCode}_{hotelCode}.json";
                _logger.LogInformation("Searching Azure Blob for HotelImageSchema. Blob={BlobName}", blobName);
                var blobClient = _containerClient.GetBlobClient(blobName);
                if (!await blobClient.ExistsAsync(cancellationToken))
                {
                    _logger.LogWarning("Hotel image schema blob not found. HotelCode={HotelCode}, DestinationCode={DestinationCode}, Blob={BlobName}", hotelCode, destinationCode, blobName);
                    return null;
                }
                cancellationToken.ThrowIfCancellationRequested();
                var response = await blobClient.DownloadContentAsync(cancellationToken);
                var schemaJson = response.Value.Content.ToString();
                if (string.IsNullOrWhiteSpace(schemaJson))
                {
                    _logger.LogWarning("Hotel image schema is empty. Blob={BlobName}", blobName);
                    return null;
                }
                _logger.LogInformation("Hotel image schema found. HotelCode={HotelCode}, DestinationCode={DestinationCode}, Blob={BlobName}", hotelCode, destinationCode, blobName);
                return schemaJson;
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Getting HotelImageSchema was cancelled. HotelCode={HotelCode}, DestinationCode={DestinationCode}", hotelCode, destinationCode);
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get HotelImageSchema. HotelCode={HotelCode}, DestinationCode={DestinationCode}", hotelCode, destinationCode);
                throw;
            }
        }
    }
}

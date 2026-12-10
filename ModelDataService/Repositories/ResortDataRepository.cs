using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelDataService.Configurations;
using ModelDataService.Interfaces;
using System.Text.Json;

namespace ModelDataService.Repositories
{
    public sealed class ResortDataRepository : IResortDataRepository
    {
        private readonly BlobContainerClient _containerClient;
        private readonly ILogger<ResortDataRepository> _logger;
        private readonly string _hotelChatData;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };
        public ResortDataRepository(IOptions<ConnectionStringSettings> connectionSettings, IOptions<AzureStorageSettings> azureStorageSettings, ILogger<ResortDataRepository> logger)
        {
            _logger = logger;
            var connectionString = connectionSettings.Value.AzureBlobStorage;
            var containerName = azureStorageSettings.Value.ContainerName;
            _hotelChatData = azureStorageSettings.Value.HotelChatData;
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException("Azure Blob Storage connection string is not configured.");
            }
            if (string.IsNullOrWhiteSpace(containerName))
            {
                throw new InvalidOperationException("Azure Storage container name is not configured.");
            }
            if (string.IsNullOrWhiteSpace(_hotelChatData))
            {
                throw new InvalidOperationException("Azure Storage hotel chat data path is not configured.");
            }
            var serviceClient = new BlobServiceClient(connectionString);
            _containerClient = serviceClient.GetBlobContainerClient(containerName);
        }
        public async Task<ResortInfo?> GetResortAsync(string hotelCode, string? destinationCode, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(hotelCode);
            hotelCode = hotelCode.Trim();
            destinationCode = destinationCode?.Trim();
            try
            {
                var filePrefix = BuildHotelFilePrefix(hotelCode, destinationCode);
                var blobPrefix = $"{_hotelChatData.TrimEnd('/')}/{filePrefix}";
                await foreach (var blobItem in _containerClient.GetBlobsAsync(traits: BlobTraits.None, states: BlobStates.None,
                    prefix: blobPrefix, cancellationToken: cancellationToken))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!blobItem.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    var resort = await ReadResortAsync(blobItem.Name, cancellationToken);
                    if (resort is null)
                    {
                        continue;
                    }
                    if (!string.Equals(resort.HotelCode, hotelCode, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (!string.IsNullOrWhiteSpace(destinationCode) && !string.Equals(resort.DestinationCode, destinationCode, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    return resort;
                }
                _logger.LogInformation("Resort data not found. " + "HotelCode={HotelCode}, DestinationCode={DestinationCode}", hotelCode, destinationCode);
                return null;
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Getting resort was cancelled. " + "HotelCode={HotelCode}, DestinationCode={DestinationCode}",
                    hotelCode,
                    destinationCode);
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get resort. " + "HotelCode={HotelCode}, DestinationCode={DestinationCode}",
                    hotelCode, destinationCode);
                throw;
            }
        }
        private async Task<ResortInfo?> ReadResortAsync(string blobName, CancellationToken cancellationToken)
        {
            try
            {
                var blobClient = _containerClient.GetBlobClient(blobName);
                await using var stream = await blobClient.OpenReadAsync(cancellationToken: cancellationToken);
                return await JsonSerializer.DeserializeAsync<ResortInfo>(stream, JsonOptions, cancellationToken);
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Invalid ResortInfo JSON in blob {BlobName}", blobName);
                return null;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to read ResortInfo blob {BlobName}", blobName);
                throw;
            }
        }
        private static string BuildHotelFilePrefix(string hotelCode, string? destinationCode)
        {
            return string.IsNullOrWhiteSpace(destinationCode) ? $"{hotelCode}_" : $"{hotelCode}_{destinationCode}_";
        }
    }
}
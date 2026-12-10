using Microsoft.Extensions.Options;
using System.Net;
using System.Text;
using System.Text.Json;

namespace MCPClient.API.Services;

public sealed class ToxicityAnalysisService : IToxicityAnalysisService
{
    private readonly HttpClient _httpClient;
    private readonly ToxicityAnalysisSettings _settings;
    private readonly ILogger<ToxicityAnalysisService> _logger;

    public ToxicityAnalysisService(HttpClient httpClient, IOptions<ToxicityAnalysisSettings> settings, ILogger<ToxicityAnalysisService> logger)
    {
        _httpClient = httpClient;
        _settings = settings.Value;
        _logger = logger;
    }
    public async Task<ToxicityScores> GetToxicityScoresAsync(string text)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _settings.Endpoint);
            request.Headers.Add("x-api-key", _settings.ApiKey);
            var requestJson = JsonSerializer.Serialize(new
            {
                text,
                region_name = "NA"
            });
            request.Content = new StringContent(requestJson, Encoding.UTF8, "application/json");
            using var response = await _httpClient.SendAsync(request);
            var json = await response.Content.ReadAsStringAsync();
            response.EnsureSuccessStatusCode();
            var result = JsonSerializer.Deserialize<ToxicityResponse>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
            return result?.Toxicity ?? new ToxicityScores();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Toxicity API failed.");
            return new ToxicityScores();
        }
    }

    public async Task<ToxicityHealthResult> APIConfigHealth(
        string? prompt = null)
    {
        if (string.IsNullOrWhiteSpace(_settings.Endpoint))
        {
            return new ToxicityHealthResult
            {
                IsHealthy = false,
                Check = "config",
                Message = "Toxicity endpoint is not configured."
            };
        }

        if (string.IsNullOrWhiteSpace(_settings.ApiKey))
        {
            return new ToxicityHealthResult
            {
                IsHealthy = false,
                Check = "config",
                Message = "Toxicity API key is not configured."
            };
        }

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post, _settings.Endpoint);

            request.Headers.Add("x-api-key", _settings.ApiKey);

            var requestJson = JsonSerializer.Serialize(new
            {
                text = string.IsNullOrWhiteSpace(prompt)
                    ? "health check"
                    : prompt,
                region_name = "NA"
            });

            request.Content = new StringContent(
                requestJson, Encoding.UTF8, "application/json");

            using var cts = new CancellationTokenSource(
                TimeSpan.FromSeconds(5));

            using var response = await _httpClient.SendAsync(
                request, cts.Token);

            var statusCode = (int)response.StatusCode;

            if (response.StatusCode is HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden)
            {
                return new ToxicityHealthResult
                {
                    IsHealthy = false,
                    Check = "apiKey",
                    StatusCode = statusCode,
                    Message = $"Endpoint reachable but API key rejected ({statusCode})."
                };
            }

            if (response.IsSuccessStatusCode)
            {
                return new ToxicityHealthResult
                {
                    IsHealthy = true,
                    Check = "endpoint+apiKey",
                    StatusCode = statusCode,
                    Message = "Endpoint reachable and API key accepted."
                };
            }

            return new ToxicityHealthResult
            {
                IsHealthy = false,
                Check = "endpoint",
                StatusCode = statusCode,
                Message = $"Endpoint returned {statusCode} {response.StatusCode}."
            };
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Toxicity health check timed out.");

            return new ToxicityHealthResult
            {
                IsHealthy = false,
                Check = "endpoint",
                Message = "Toxicity endpoint timed out."
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Toxicity config health check failed.");

            return new ToxicityHealthResult
            {
                IsHealthy = false,
                Check = "endpoint",
                Message = "Toxicity endpoint unreachable."
            };
        }
    }
}

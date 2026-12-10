using System.Globalization;
using System.Text;
using System.Text.Json;
using ALG.AI.Agentic.Core;
using MCPClient.API.Interfaces;
using Microsoft.Extensions.Options;

namespace MCPClient.API.Services;

/// <summary>
/// Spec 0013 section 4.1: Azure AI Language PII entity recognition over REST, as a typed HttpClient
/// (no SDK package). The text goes in one request as up to five documents of at most 5,120 characters,
/// with <c>loggingOptOut</c> so Azure keeps none of it. Fails open; never logs the text or any entity.
/// </summary>
public sealed class PiiDetectionService : IPiiDetectionService
{
    /// <summary>Azure AI Language's per-document limit, in UTF-16 units.</summary>
    public const int MaxDocumentLength = 5120;

    /// <summary>Documents per request; text past <c>MaxDocuments * MaxDocumentLength</c> is not checked.</summary>
    public const int MaxDocuments = 5;

    private const string AnalyzePath = "/language/:analyze-text?api-version=2023-04-01";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly PiiDetectionSettings _settings;
    private readonly ILogger<PiiDetectionService> _logger;

    public PiiDetectionService(HttpClient httpClient, IOptions<PiiDetectionSettings> settings, ILogger<PiiDetectionService> logger)
    {
        _httpClient = httpClient;
        _settings = settings.Value;
        _logger = logger;
    }

    public async Task<bool> ContainsPiiAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var chunks = Chunk(text, out var truncated);

        if (truncated)
        {
            _logger.LogWarning("PII check truncated. Length={Length}", text.Length);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_settings.Timeout);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _settings.Endpoint.TrimEnd('/') + AnalyzePath);
            request.Headers.Add("Ocp-Apim-Subscription-Key", _settings.ApiKey);
            request.Content = new StringContent(JsonSerializer.Serialize(Body(chunks), JsonOptions), Encoding.UTF8, "application/json");

            using var response = await _httpClient.SendAsync(request, timeout.Token);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("PII check failed open. Reason={Reason}, StatusCode={StatusCode}", "status", (int)response.StatusCode);
                return false;
            }

            var json = await response.Content.ReadAsStringAsync(timeout.Token);

            return Evaluate(json);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("PII check failed open. Reason={Reason}", "timeout");
            return false;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("PII check failed open. Reason={Reason}, Error={Error}", "network", ex.HttpRequestError);
            return false;
        }
        catch (JsonException)
        {
            _logger.LogWarning("PII check failed open. Reason={Reason}", "unparsable");
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The type only: an exception message could echo the request.
            _logger.LogWarning("PII check failed open. Reason={Reason}, Exception={Exception}", "error", ex.GetType().Name);
            return false;
        }
    }

    /// <summary>
    /// Consecutive chunks of at most <see cref="MaxDocumentLength"/> UTF-16 units, never splitting a
    /// surrogate pair, at most <see cref="MaxDocuments"/>. <paramref name="truncated"/> is set when text is left over.
    /// </summary>
    public static IReadOnlyList<string> Chunk(string text, out bool truncated)
    {
        var chunks = new List<string>();
        var start = 0;

        while (start < text.Length && chunks.Count < MaxDocuments)
        {
            var length = Math.Min(MaxDocumentLength, text.Length - start);
            var end = start + length;

            if (end < text.Length && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
            {
                length--;
            }

            chunks.Add(text.Substring(start, length));
            start += length;
        }

        truncated = start < text.Length;
        return chunks;
    }

    private object Body(IReadOnlyList<string> chunks) => new
    {
        kind = "PiiEntityRecognition",
        parameters = new
        {
            modelVersion = "latest",
            domain = "none",
            loggingOptOut = true,
            piiCategories = _settings.CategoryList
        },
        analysisInput = new
        {
            documents = chunks.Select((chunk, index) => new
            {
                id = (index + 1).ToString(CultureInfo.InvariantCulture),
                language = "en",
                text = chunk
            })
        }
    };

    /// <summary>
    /// A hit in any document wins, even when other chunks returned errors (human decision). Errors or no
    /// documents only fail open when nothing was found.
    /// </summary>
    private bool Evaluate(string json)
    {
        using var document = JsonDocument.Parse(json);

        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("results", out var results)
            || results.ValueKind != JsonValueKind.Object
            || !results.TryGetProperty("documents", out var documents)
            || documents.ValueKind != JsonValueKind.Array)
        {
            _logger.LogWarning("PII check failed open. Reason={Reason}", "unparsable");
            return false;
        }

        foreach (var analysed in documents.EnumerateArray())
        {
            if (analysed.ValueKind == JsonValueKind.Object
                && analysed.TryGetProperty("entities", out var entities)
                && entities.ValueKind == JsonValueKind.Array
                && entities.EnumerateArray().Any(IsConfident))
            {
                return true;
            }
        }

        var errorCount = results.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array
            ? errors.GetArrayLength()
            : 0;

        if (errorCount > 0)
        {
            _logger.LogWarning("PII check failed open. Reason={Reason}, Errors={Errors}", "documentError", errorCount);
            return false;
        }

        if (documents.GetArrayLength() == 0)
        {
            _logger.LogWarning("PII check failed open. Reason={Reason}", "noDocuments");
            return false;
        }

        return false;
    }

    private bool IsConfident(JsonElement entity) =>
        entity.ValueKind == JsonValueKind.Object
        && entity.TryGetProperty("confidenceScore", out var score)
        && score.ValueKind == JsonValueKind.Number
        && score.GetDouble() >= _settings.MinConfidence;
}

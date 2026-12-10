using System.Net;
using System.Text;
using System.Text.Json;
using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.Safety;

/// <summary>
/// Spec 0013 AC13, AC14 and AC22: the Azure AI Language PII call over a fake HttpMessageHandler. It fails
/// open with one Warning that never carries the text, applies the confidence floor, sends the contract
/// fields, and chunks long text into at most five documents where a hit beats an error.
/// </summary>
public sealed class PiiDetectionServiceTests
{
    private const string GuestText = "reach me at guest-secret@example.com";
    private const string EntityText = "entity-leak-marker";

    private static PiiDetectionSettings Settings(TimeSpan? timeout = null, string endpoint = "https://language.example.com/") => new()
    {
        Enabled = true,
        Endpoint = endpoint,
        ApiKey = "test-key",
        Categories = "Email, PhoneNumber,,CreditCardNumber",
        MinConfidence = 0.8,
        Timeout = timeout ?? TimeSpan.FromSeconds(5)
    };

    // ================================================================
    // AC13: fail open
    // ================================================================

    [Theory]
    [InlineData("status500")]
    [InlineData("network")]
    [InlineData("unparsable")]
    [InlineData("documentErrors")]
    [InlineData("emptyDocuments")]
    [InlineData("timeout")]
    public async Task ContainsPiiAsync_ShouldReturnFalseAndLogWithoutText_WhenServiceFails(string failure)
    {
        // Arrange
        var handler = new StubHandler(async (_, ct) =>
        {
            switch (failure)
            {
                case "status500":
                    return Json("{\"error\":\"" + EntityText + "\"}", HttpStatusCode.InternalServerError);
                case "network":
                    throw new HttpRequestException("connection refused");
                case "unparsable":
                    return Json("not json " + EntityText);
                case "documentErrors":
                    return Json(Reply(documents: "[]", errors: "[{\"id\":\"1\",\"error\":{\"code\":\"InvalidDocument\",\"message\":\"too long\"}}]"));
                case "emptyDocuments":
                    return Json(Reply(documents: "[]"));
                default:
                    await Task.Delay(Timeout.Infinite, ct);
                    throw new InvalidOperationException("unreachable");
            }
        });
        var (service, logger) = Create(handler, Settings(timeout: failure == "timeout" ? TimeSpan.FromMilliseconds(50) : null));

        // Act
        var found = await service.ContainsPiiAsync(GuestText);

        // Assert
        Assert.False(found);
        var warning = Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.DoesNotContain("guest-secret", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(logger.Entries, e => e.Message.Contains("guest-secret", StringComparison.Ordinal) || e.Message.Contains(EntityText, StringComparison.Ordinal));
        Assert.All(logger.Entries, e => Assert.Null(e.Exception));
    }

    [Fact]
    public async Task ContainsPiiAsync_ShouldThrow_WhenCallerCancels()
    {
        // Arrange
        using var caller = new CancellationTokenSource();
        var handler = new StubHandler(async (_, ct) =>
        {
            caller.Cancel();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        });
        var (service, logger) = Create(handler, Settings());

        // Act / Assert: a caller cancel is not a timeout; it propagates.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ContainsPiiAsync(GuestText, caller.Token));
        Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Warning);
    }

    // ================================================================
    // AC14: confidence floor and the request contract
    // ================================================================

    [Theory]
    [InlineData(0.79, false)]
    [InlineData(0.8, true)]
    [InlineData(0.95, true)]
    public async Task ContainsPiiAsync_ShouldApplyMinConfidence_WhenEntitiesReturned(double score, bool expected)
    {
        // Arrange
        var handler = new StubHandler((_, _) => Task.FromResult(Json(Reply(documents: "[" + Document("1", score) + "]"))));
        var (service, logger) = Create(handler, Settings());

        // Act
        var found = await service.ContainsPiiAsync(GuestText);

        // Assert
        Assert.Equal(expected, found);
        Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task ContainsPiiAsync_ShouldSendCategoriesKindAndKey_WhenCalled()
    {
        // Arrange
        var handler = new StubHandler((_, _) => Task.FromResult(Json(Reply(documents: "[" + Document("1") + "]"))));
        var (service, _) = Create(handler, Settings());

        // Act
        await service.ContainsPiiAsync(GuestText);

        // Assert
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://language.example.com/language/:analyze-text?api-version=2023-04-01", request.Uri);
        Assert.Equal("test-key", request.Key);

        var body = request.Body.RootElement;
        Assert.Equal("PiiEntityRecognition", body.GetProperty("kind").GetString());
        var parameters = body.GetProperty("parameters");
        Assert.True(parameters.GetProperty("loggingOptOut").GetBoolean());
        Assert.Equal("latest", parameters.GetProperty("modelVersion").GetString());
        Assert.Equal("none", parameters.GetProperty("domain").GetString());
        Assert.Equal(new[] { "Email", "PhoneNumber", "CreditCardNumber" }, parameters.GetProperty("piiCategories").EnumerateArray().Select(c => c.GetString()));

        var document = Assert.Single(request.Documents);
        Assert.Equal("1", document.GetProperty("id").GetString());
        Assert.Equal("en", document.GetProperty("language").GetString());
        Assert.Equal(GuestText, document.GetProperty("text").GetString());
    }

    // ================================================================
    // AC22: chunking
    // ================================================================

    [Theory]
    [InlineData("12k")]
    [InlineData("30k")]
    [InlineData("surrogate")]
    [InlineData("errorOnEveryChunk")]
    [InlineData("errorOnSomeChunks")]
    [InlineData("errorThenHit")]
    public async Task ContainsPiiAsync_ShouldChunkText_WhenLongerThanDocumentLimit(string scenario)
    {
        // Arrange
        const string Card = "4111111111111111";
        var text = scenario switch
        {
            // The card number sits only in the third 5,120-character chunk.
            "12k" => new string('a', 10_300) + Card + new string('a', 12_000 - 10_300 - Card.Length),
            "30k" => new string('a', 30_000),
            // An emoji's surrogate pair starts at unit 5,119 and would straddle the boundary.
            "surrogate" => new string('a', 5_119) + "😀" + new string('b', 10),
            _ => new string('a', 12_000)
        };

        var handler = new StubHandler((request, _) =>
        {
            var documents = request.Documents.ToList();
            var ids = documents.Select(d => d.GetProperty("id").GetString()!).ToList();

            var reply = scenario switch
            {
                "12k" => Reply(documents: "[" + string.Join(",", documents.Select(d =>
                    Document(d.GetProperty("id").GetString()!, d.GetProperty("text").GetString()!.Contains(Card) ? 0.95 : null))) + "]"),
                "errorOnEveryChunk" => Reply(documents: "[]", errors: "[" + string.Join(",", ids.Select(Error)) + "]"),
                "errorOnSomeChunks" => Reply(documents: "[" + Document("1") + "," + Document("3") + "]", errors: "[" + Error("2") + "]"),
                "errorThenHit" => Reply(documents: "[" + Document("2", 0.95) + "," + Document("3") + "]", errors: "[" + Error("1") + "]"),
                _ => Reply(documents: "[" + string.Join(",", ids.Select(id => Document(id))) + "]")
            };

            return Task.FromResult(Json(reply));
        });
        var (service, logger) = Create(handler, Settings());

        // Act
        var found = await service.ContainsPiiAsync(text);

        // Assert: one request per check, whatever the length.
        var request = Assert.Single(handler.Requests);
        var sent = request.Documents.Select(d => d.GetProperty("text").GetString()!).ToList();
        Assert.All(sent, chunk => Assert.True(chunk.Length <= PiiDetectionService.MaxDocumentLength));
        Assert.Equal(Enumerable.Range(1, sent.Count).Select(i => i.ToString()), request.Documents.Select(d => d.GetProperty("id").GetString()));

        switch (scenario)
        {
            case "12k":
                Assert.Equal(3, sent.Count);
                Assert.Contains(Card, sent[2]);
                Assert.True(found);
                Assert.Equal(text, string.Concat(sent));
                break;

            case "30k":
                Assert.Equal(5, sent.Count);
                Assert.False(found);
                var warning = Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning);
                Assert.Contains("30000", warning.Message, StringComparison.Ordinal);
                Assert.DoesNotContain("aaaa", warning.Message, StringComparison.Ordinal);
                break;

            case "surrogate":
                Assert.Equal(2, sent.Count);
                Assert.Equal(5_119, sent[0].Length);
                Assert.StartsWith("😀", sent[1], StringComparison.Ordinal);
                Assert.False(char.IsHighSurrogate(sent[0][^1]));
                Assert.Equal(text, string.Concat(sent));
                break;

            case "errorOnEveryChunk":
            case "errorOnSomeChunks":
                Assert.Equal(3, sent.Count);
                Assert.False(found);
                Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning);
                break;

            case "errorThenHit":
                // A hit beats an error (human decision).
                Assert.True(found);
                Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Warning);
                break;
        }
    }

    // ================================================================
    // SCAFFOLD
    // ================================================================

    private static (PiiDetectionService Service, TestLogger<PiiDetectionService> Logger) Create(StubHandler handler, PiiDetectionSettings settings)
    {
        var logger = new TestLogger<PiiDetectionService>();
        return (new PiiDetectionService(new HttpClient(handler), Options.Create(settings), logger), logger);
    }

    private static string Reply(string documents, string errors = "[]") =>
        $"{{\"kind\":\"PiiEntityRecognitionResults\",\"results\":{{\"documents\":{documents},\"errors\":{errors},\"modelVersion\":\"2023-09-01\"}}}}";

    /// <summary>A result document; with a score, it carries one entity at that confidence.</summary>
    private static string Document(string id, double? score = null) =>
        score is null
            ? $"{{\"id\":\"{id}\",\"redactedText\":\"\",\"entities\":[],\"warnings\":[]}}"
            : $"{{\"id\":\"{id}\",\"redactedText\":\"\",\"entities\":[{{\"text\":\"{EntityText}\",\"category\":\"CreditCardNumber\",\"offset\":0,\"length\":16,\"confidenceScore\":{score.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}],\"warnings\":[]}}";

    private static string Error(string id) =>
        $"{{\"id\":\"{id}\",\"error\":{{\"code\":\"InvalidArgument\",\"message\":\"Invalid document\"}}}}";

    private static HttpResponseMessage Json(string content, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(content, Encoding.UTF8, "application/json") };

    private sealed record SentRequest(HttpMethod Method, string Uri, string? Key, JsonDocument Body)
    {
        public IEnumerable<JsonElement> Documents => Body.RootElement.GetProperty("analysisInput").GetProperty("documents").EnumerateArray();
    }

    /// <summary>A fake transport: records each request (with its body read up front) and answers from a script.</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<SentRequest, CancellationToken, Task<HttpResponseMessage>> _respond;

        public StubHandler(Func<SentRequest, CancellationToken, Task<HttpResponseMessage>> respond)
        {
            _respond = respond;
        }

        public List<SentRequest> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            var key = request.Headers.TryGetValues("Ocp-Apim-Subscription-Key", out var values) ? values.Single() : null;
            var sent = new SentRequest(request.Method, request.RequestUri!.ToString(), key, JsonDocument.Parse(body));
            Requests.Add(sent);

            return await _respond(sent, cancellationToken);
        }
    }
}

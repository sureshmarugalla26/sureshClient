using System.Net;
using System.Net.Http.Json;
using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Services;
using Microsoft.Extensions.Logging;

namespace ALG.AI.Agentic.Tests.ServerApi;

public sealed class ServerApiResponseTests
{
    private readonly TestLogger<ServerApiResponseTests> _logger = new();

    [Fact]
    public async Task UpstreamSuccess_ReturnsServerEnvelopeUnchanged()
    {
        var upstream = new CommonResponse { Status = 200, Data = "payload" };

        var result = await RelayAsync(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(upstream)
        }));

        Assert.Equal(200, result.Status);
        Assert.Equal("payload", result.Data?.ToString());
    }

    [Fact]
    public async Task UpstreamError_ReturnsEnvelopeWithUpstreamStatusInsteadOfThrowing()
    {
        var result = await RelayAsync(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));

        Assert.Equal(500, result.Status);
        Assert.Contains("500", result.ErrorMessage);
        Assert.Null(result.Data);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task UpstreamUnreachable_ReturnsBadGatewayEnvelope()
    {
        var result = await RelayAsync(_ => throw new HttpRequestException("connection refused"));

        Assert.Equal(502, result.Status);
        Assert.Contains("unreachable", result.ErrorMessage);
    }

    [Fact]
    public async Task UpstreamEmptyBody_ReturnsBadGatewayEnvelope()
    {
        var result = await RelayAsync(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("null")
        }));

        Assert.Equal(502, result.Status);
    }

    [Fact]
    public async Task Cancellation_Propagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ServerApiResponse.RelayAsync(ct => Task.FromCanceled<HttpResponseMessage>(ct), "Test", _logger, cts.Token));
    }

    private Task<CommonResponse> RelayAsync(Func<CancellationToken, Task<HttpResponseMessage>> send) =>
        ServerApiResponse.RelayAsync(send, "Test", _logger, CancellationToken.None);
}

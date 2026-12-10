using ALG.AI.Agentic.Core;

namespace MCPClient.API.Services;

/// <summary>
/// Relays a Server API call as a <see cref="CommonResponse"/>. Upstream failures come back in the
/// envelope (status in the body, HTTP 200) instead of escaping as an unhandled exception.
/// </summary>
public static class ServerApiResponse
{
    public static async Task<CommonResponse> RelayAsync(
        Func<CancellationToken, Task<HttpResponseMessage>> send,
        string operation,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await send(cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            logger.LogError(ex, "Server API unreachable during {Operation}", operation);
            return Error(StatusCodes.Status502BadGateway, $"{operation} failed: Server API is unreachable.");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                logger.LogError("Server API returned {StatusCode} during {Operation}", (int)response.StatusCode, operation);
                return Error((int)response.StatusCode, $"{operation} failed: Server API returned {(int)response.StatusCode}.");
            }

            var result = await response.Content.ReadFromJsonAsync<CommonResponse>(cancellationToken);
            if (result is null)
            {
                logger.LogError("Server API returned an empty body during {Operation}", operation);
                return Error(StatusCodes.Status502BadGateway, $"{operation} failed: Server API returned an empty response.");
            }

            return result;
        }
    }

    private static CommonResponse Error(int status, string message) => new()
    {
        Status = status,
        ErrorMessage = message,
        Data = null
    };
}

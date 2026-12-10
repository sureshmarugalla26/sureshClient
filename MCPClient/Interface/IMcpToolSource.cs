using MCPClient.API.Models.RegisteredMcpTool;

namespace MCPClient.API.Interfaces;

/// <summary>
/// Connects to the configured MCP server and lists its tools. The singleton
/// <see cref="Services.McpToolRegistry"/> decides when to call it (spec 0003 C1).
/// </summary>
public interface IMcpToolSource
{
    /// <summary>
    /// Connects to the configured MCP server. Throws on failure, including
    /// <see cref="InvalidOperationException"/> when "MCPServer" is missing or invalid.
    /// </summary>
    Task<IAsyncDisposable> ConnectAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists the tools on <paramref name="connection"/> and wraps each one in a
    /// <see cref="Models.ValidatedMcpTool"/> that calls <paramref name="onInvocationFailure"/> when the
    /// tool throws. Throws on failure.
    /// </summary>
    Task<IReadOnlyList<RegisteredMcpTool>> ListToolsAsync(
        IAsyncDisposable connection,
        Action onInvocationFailure,
        CancellationToken cancellationToken = default);
}

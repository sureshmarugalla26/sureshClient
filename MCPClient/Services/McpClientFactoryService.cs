using ModelContextProtocol.Client;
using Microsoft.Extensions.Logging;

public sealed class McpClientFactoryService
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<McpClientFactoryService> _logger;

    public McpClientFactoryService(IConfiguration configuration, ILogger<McpClientFactoryService> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }
    public async Task<McpClient> CreateAsync(string serverName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverName);
        // var url = _configuration[$"McpServers:{serverName}:Url"];
        var url = _configuration["MCPServer"];
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new InvalidOperationException($"MCP endpoint for server '{serverName}' is not configured.");
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint))
        {
            throw new InvalidOperationException($"Invalid MCP endpoint configured for server '{serverName}': {url}");
        }
        _logger.LogInformation("Creating MCP client. Server={ServerName}, Endpoint={Endpoint}", serverName, endpoint);
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = endpoint,
            TransportMode = HttpTransportMode.StreamableHttp,
            ConnectionTimeout = TimeSpan.FromSeconds(30)
        });
        var client = await McpClient.CreateAsync(transport, cancellationToken: cancellationToken);
        _logger.LogInformation("MCP client created successfully. Server={ServerName}", serverName);
        return client;
    }
}

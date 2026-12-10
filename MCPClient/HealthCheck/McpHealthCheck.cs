using Microsoft.Extensions.Diagnostics.HealthChecks;
using MCPClient.API.Services;

namespace MCPClient.HealthCheck
{
    public sealed class McpHealthCheck : IHealthCheck
    {
        private readonly McpToolRegistry _toolRegistry;
        private readonly ILogger<McpHealthCheck> _logger;

        public McpHealthCheck(
            McpToolRegistry toolRegistry,
            ILogger<McpHealthCheck> logger)
        {
            _toolRegistry = toolRegistry;
            _logger = logger;
        }

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            try
            {
                // A live connect + list each time; the shared tool catalog is not used (spec 0003 C1).
                var toolCount = await _toolRegistry.ProbeAsync(
                    cancellationToken);

                if (toolCount == 0)
                {
                    return HealthCheckResult.Unhealthy(
                        "MCP server is not available or no tools were discovered.");
                }

                _logger.LogInformation(
                    "MCP health check successful. Tool count: {ToolCount}",
                    toolCount);

                return HealthCheckResult.Healthy(
                    $"MCP server is healthy. {toolCount} tools available.");
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "MCP health check failed.");

                return HealthCheckResult.Unhealthy(
                    "Unable to connect to MCP server.",
                    ex);
            }
        }
    }
}

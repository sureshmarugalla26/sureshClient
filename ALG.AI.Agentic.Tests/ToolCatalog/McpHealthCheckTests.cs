using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.Streaming;
using MCPClient.API.Services;
using MCPClient.HealthCheck;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.ToolCatalog;

/// <summary>Spec 0003 AC5: <c>/health</c> stays a live probe with today's results and messages.</summary>
public sealed class McpHealthCheckTests
{
    private const string NoToolsMessage = "MCP server is not available or no tools were discovered.";
    private const string ConnectMessage = "Unable to connect to MCP server.";

    [Fact]
    public async Task CheckHealthAsync_ShouldBeHealthy_WhenToolsAreDiscovered()
    {
        // Arrange
        var source = new FakeMcpToolSource("ToolA", "ToolB");
        var check = CreateCheck(source);

        // Act
        var result = await check.CheckHealthAsync(new HealthCheckContext());

        // Assert
        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Equal("MCP server is healthy. 2 tools available.", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_ShouldBeUnhealthy_WhenNoToolsAreDiscovered()
    {
        // Arrange
        var check = CreateCheck(new FakeMcpToolSource());

        // Act
        var result = await check.CheckHealthAsync(new HealthCheckContext());

        // Assert
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal(NoToolsMessage, result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_ShouldBeUnhealthyWithNoToolsMessage_WhenProbeFails()
    {
        // Arrange: a non-cancellation failure makes the probe return 0.
        var check = CreateCheck(new FakeMcpToolSource("ToolA") { ConnectFailure = _ => new HttpRequestException("down") });

        // Act
        var result = await check.CheckHealthAsync(new HealthCheckContext());

        // Assert
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal(NoToolsMessage, result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_ShouldBeUnhealthyWithConnectMessage_WhenCancelled()
    {
        // Arrange
        var check = CreateCheck(new FakeMcpToolSource("ToolA") { ConnectFailure = _ => new OperationCanceledException() });

        // Act
        var result = await check.CheckHealthAsync(new HealthCheckContext());

        // Assert
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal(ConnectMessage, result.Description);
        Assert.IsAssignableFrom<OperationCanceledException>(result.Exception);
    }

    private static McpHealthCheck CreateCheck(FakeMcpToolSource source)
    {
        var registry = new McpToolRegistry(
            source,
            Options.Create(new ChatLatencySettings()),
            new ManualTimeProvider(),
            new TestLogger<McpToolRegistry>());

        return new McpHealthCheck(registry, new TestLogger<McpHealthCheck>());
    }
}

namespace MCPClient.API.Models.Routing;

public sealed class RoutingDecision
{
    public bool RequiresMcp { get; init; }
    public IReadOnlyList<MCPClient.API.Models.RegisteredMcpTool.RegisteredMcpTool> Tools { get; init; } = [];
    public string? Reason { get; init; }
}
namespace MCPClient.API.Models;

/// <summary>How a <see cref="Services.McpToolRegistry"/> request was served (spec 0003 C1).</summary>
public enum CatalogOutcome
{
    Cached,
    Loaded,
    Refreshed,
    Empty
}

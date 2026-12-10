namespace MCPClient.API.Models;

/// <summary>The tools returned by the catalog and how they were obtained.</summary>
public sealed record ToolCatalogResult(
    IReadOnlyList<RegisteredMcpTool.RegisteredMcpTool> Tools,
    CatalogOutcome Outcome);

namespace MCPClient.API.Services.Streaming;

/// <summary>
/// Maps an internal MCP tool name to the public label sent in <c>status tools</c>. Internal tool
/// names never reach the client; a name with no public label maps to null. Names compare
/// case-insensitively, as the orchestrator's capability flags do, so a label agrees with its flag.
/// </summary>
public static class ToolLabels
{
    public static string? ToPublicLabel(string? toolName)
    {
        if (string.IsNullOrEmpty(toolName))
        {
            return null;
        }

        if (toolName.Contains("PowerReview", StringComparison.OrdinalIgnoreCase))
        {
            return "reviews";
        }

        return toolName.ToUpperInvariant() switch
        {
            "GETRESORTCONTENT" => "resort",
            "GET_RESTAURANT_MENU" => "menu",
            "GETHOTELIMAGES" => "images",
            "GETSUGGESTIONPACKAGES" => "packages",
            _ => null
        };
    }
}

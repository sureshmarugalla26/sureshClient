// using ModelContextProtocol.Client;

// namespace MCPClient.API.Models.RegisteredMcpTool
// {
//     public sealed class RegisteredMcpTool
//     {
//         public required string ServerName { get; init; }
//         public required McpClientTool Tool { get; init; }
//         public string ToolName => Tool.Name;
//         public string? Description => Tool.Description;
//     }
// }

using Microsoft.Extensions.AI;
namespace MCPClient.API.Models.RegisteredMcpTool;

public sealed class RegisteredMcpTool
{
    public required string ServerName { get; init; }

    public required AIFunction Tool { get; init; }

    public string ToolName =>
        Tool.Name;

    public string? Description =>
        Tool.Description;
}
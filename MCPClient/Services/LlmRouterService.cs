//using Microsoft.Extensions.AI;
//using MCPClient.API.Models.RegisteredMcpTool;
//using MCPClient.API.Models.Routing;
//using System.Text.Json;

//namespace MCPClient.API.Services;

//public sealed class LlmRouterService
//{
//    private readonly IChatClient _chatClient;
//    private readonly McpToolRegistry _toolRegistry;
//    private readonly ILogger<LlmRouterService> _logger;

//    public LlmRouterService(IChatClient chatClient, McpToolRegistry toolRegistry, ILogger<LlmRouterService> logger)
//    {
//        _chatClient = chatClient;
//        _toolRegistry = toolRegistry;
//        _logger = logger;
//    }

//    public async Task<RoutingDecision> RouteAsync(string userRequest, CancellationToken cancellationToken = default)
//    {
//        ArgumentException.ThrowIfNullOrWhiteSpace(userRequest);
//        var registeredTools = await _toolRegistry.GetToolsAsync(cancellationToken);
//        _logger.LogInformation("Routing user request against {ToolCount} discovered MCP tools.", registeredTools.Count);
//        if (registeredTools.Count == 0)
//        {
//            _logger.LogWarning("No MCP tools are available for routing.");
//            return new RoutingDecision
//            {
//                RequiresMcp = false,
//                Tools = [],
//                Reason = "No MCP capabilities are currently available."
//            };
//        }
//        var toolCatalog = string.Join("\n\n", registeredTools.Select(tool =>
//                $"""
//                Server: {tool.ServerName}
//                Tool: {tool.ToolName}
//                Description: {tool.Description ?? "No description provided."}
//                """));
//        var messages = new List<ChatMessage>
//        {
//            new(
//                ChatRole.System,
//                """
//                You are the request routing component of an enterprise
//                hotel and resort AI platform.

//                Your ONLY responsibility is to determine whether the
//                user's request requires an MCP capability and, if so,
//                identify the most relevant available MCP tools.

//                You MUST NOT answer the user's request.

//                You MUST NOT execute any tools.

//                You MUST NOT invent tools.

//                IMPORTANT:

//                1. If the request is conversational or does not require
//                   factual information from an MCP server, set
//                   "requiresMcp" to false.

//                Examples:
//                - Hi
//                - Hello
//                - Thanks
//                - How are you?
//                - What can you do?

//                2. If the request requires resort or review information
//                   available through an MCP tool, set "requiresMcp" to true
//                   and select the most specific relevant tool(s).

//                Examples:
//                - What are the amenities at hotel 37868?
//                - What activities are available?
//                - What are the hotel policies?
//                - What is the review rating?

//                3. Do not select unrelated tools.

//                4. Prefer the most specific tool over a broad tool.

//                5. If no available MCP capability can answer the request,
//                   set "requiresMcp" to false.

//                6. Return ONLY valid JSON.

//                Required format:

//                {
//                  "requiresMcp": true,
//                  "toolNames": [
//                    "GetResortAmenities"
//                  ],
//                  "reason": "The request requires resort amenity information."
//                }

//                For a request that does not require MCP:

//                {
//                  "requiresMcp": false,
//                  "toolNames": [],
//                  "reason": "The request is conversational."
//                }
//                """),

//            new(
//                ChatRole.User,
//                $"""
//                User request:

//                {userRequest}

//                Available MCP capabilities:

//                {toolCatalog}
//                """)
//        };
//        var response = await _chatClient.GetResponseAsync(messages, cancellationToken: cancellationToken);
//        var routerResponse = response.Text;
//        if (string.IsNullOrWhiteSpace(routerResponse))
//        {
//            _logger.LogWarning("LLM router returned an empty response.");
//            return new RoutingDecision
//            {
//                RequiresMcp = false,
//                Tools = [],
//                Reason = "The router returned an empty response."
//            };
//        }
//        var parsedDecision = ParseRoutingDecision(routerResponse);
//        if (parsedDecision is null)
//        {
//            _logger.LogWarning("Unable to parse LLM routing decision. Response={Response}", routerResponse);
//            return new RoutingDecision
//            {
//                RequiresMcp = false,
//                Tools = [],
//                Reason = "The router response could not be interpreted."
//            };
//        }
//        if (!parsedDecision.RequiresMcp)
//        {
//            _logger.LogInformation("Router determined that MCP is not required. Reason={Reason}", parsedDecision.Reason);
//            return new RoutingDecision
//            {
//                RequiresMcp = false,
//                Tools = [],
//                Reason = parsedDecision.Reason
//            };
//        }
//        if (parsedDecision.ToolNames.Count == 0)
//        {
//            _logger.LogWarning("Router determined that MCP is required but selected no tools. " + "Reason={Reason}", parsedDecision.Reason);
//            return new RoutingDecision
//            {
//                RequiresMcp = true,
//                Tools = [],
//                Reason = parsedDecision.Reason ?? "MCP was required but no suitable capability was selected."
//            };
//        }
//        var selectedTools = await _toolRegistry.GetToolsByNameAsync(parsedDecision.ToolNames, cancellationToken);
//        _logger.LogInformation("Router selected {SelectedToolCount} MCP tools. Reason={Reason}", selectedTools.Count, parsedDecision.Reason);
//        foreach (var selectedTool in selectedTools)
//        {
//            _logger.LogInformation("ROUTED MCP TOOL: Server={ServerName}, Tool={ToolName}", selectedTool.ServerName, selectedTool.ToolName);
//        }
//        if (selectedTools.Count == 0)
//        {
//            _logger.LogWarning("Router selected tool names that were not found in the registry.");
//            return new RoutingDecision
//            {
//                RequiresMcp = true,
//                Tools = [],
//                Reason = "The selected MCP capabilities were not available."
//            };
//        }
//        return new RoutingDecision
//        {
//            RequiresMcp = true,
//            Tools = selectedTools,
//            Reason = parsedDecision.Reason
//        };
//    }
//    private sealed class RouterResponse
//    {
//        public bool RequiresMcp { get; init; }
//        public List<string> ToolNames { get; init; } = [];
//        public string? Reason { get; init; }
//    }
//    private static RouterResponse? ParseRoutingDecision(string response)
//    {
//        try
//        {
//            var json = response.Trim();
//            if (json.StartsWith("```", StringComparison.Ordinal))
//            {
//                var firstNewLine = json.IndexOf('\n');
//                if (firstNewLine >= 0)
//                {
//                    json = json[(firstNewLine + 1)..];
//                }
//                var closingFence = json.LastIndexOf("```", StringComparison.Ordinal);
//                if (closingFence >= 0)
//                {
//                    json = json[..closingFence];
//                }
//            }
//            using var document = JsonDocument.Parse(json);
//            var root = document.RootElement;
//            var requiresMcp = root.TryGetProperty("requiresMcp", out var requiresMcpElement) && requiresMcpElement.ValueKind == JsonValueKind.True;
//            var toolNames = new List<string>();
//            if (root.TryGetProperty("toolNames", out var toolNamesElement) && toolNamesElement.ValueKind == JsonValueKind.Array)
//            {
//                toolNames = toolNamesElement.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
//                    .Select(x => x.GetString())
//                    .Where(x => !string.IsNullOrWhiteSpace(x))
//                    .Select(x => x!.Trim())
//                    .Distinct(StringComparer.OrdinalIgnoreCase)
//                    .ToList();
//            }
//            string? reason = null;
//            if (root.TryGetProperty("reason", out var reasonElement) && reasonElement.ValueKind == JsonValueKind.String)
//            {
//                reason = reasonElement.GetString();
//            }
//            return new RouterResponse
//            {
//                RequiresMcp = requiresMcp,
//                ToolNames = toolNames,
//                Reason = reason
//            };
//        }
//        catch (JsonException)
//        {
//            return null;
//        }
//    }
//}
using System.Diagnostics;

namespace MCPClient.Interface
{
	public interface IArizeTracingService
	{
		// Activity creation
		Activity? StartActivity(string activityName, ActivityKind kind = ActivityKind.Internal);
		// Root chat request
		void SetChatRequest(Activity? activity, string sessionId, string agentName, string serviceName, string environment, string prompt);
		// Execution stages
		void SetIntent(Activity? activity, string intent, double? confidence = null);
		void SetConversationContext(Activity? activity, int previousMessageCount, int currentMessageCount);
		void SetToolDiscovery(Activity? activity, int discoveredToolCount, IEnumerable<string>? discoveredToolNames = null);
		void SetToolSelection(Activity? activity, IEnumerable<string>? selectedToolNames);
		// LLM
		void SetLlmMetadata(Activity? activity, string provider, string model, string requestType);
		void SetLlmInput(Activity? activity, string input, string mimeType = "application/json");
		void SetLlmOutput(Activity? activity, string output, string mimeType = "application/json");
		void SetTokenUsage(Activity? activity, long? promptTokens, long? completionTokens, long? totalTokens = null);
		// MCP tool execution
		void SetMcpToolDetails(Activity? activity, string serverName, string toolName);
		void SetMcpToolResult(Activity? activity, bool succeeded, string? result = null);
		// Final response
		void SetChatOutput(Activity? activity, string? response, int responseStatus, bool isFallback = false);
		void SetChatSummary(Activity? activity, string intent, IEnumerable<string>? usedToolNames);
		// Errors and status
		void SetError(Activity? activity, Exception exception);
		void SetSuccess(Activity? activity);
		void SetFailure(Activity? activity, string? description = null);
		void SetStageInput(Activity? activity, string input, string mimeType = "application/json");
		void SetStageOutput(Activity? activity, string output, string mimeType = "application/json");
		// LLM model, detailed usage and cost (used by ArizeChatClient)
		void SetLlmModel(Activity? activity, string? modelName, string provider, string system);
		void SetUsageDetails(Activity? activity, Microsoft.Extensions.AI.UsageDetails? usage);
		void SetLlmCost(Activity? activity, MCPClient.Services.Telemetry.LlmCost? cost);
	}
}

using ALG.AI.Agentic.Core;
using MCPClient.Interface;
using MCPClient.Services.Telemetry;
using Microsoft.Extensions.AI;
using System.Diagnostics;

namespace MCPClient.Services
{
	public class ArizeTracingService : IArizeTracingService
	{
		private static readonly ActivitySource ActivitySource = new(Constants.ACTIVITY_SOURCE_NAME);
		// ================================================================
		// ACTIVITY CREATION
		// ================================================================
		public Activity? StartActivity(string activityName, ActivityKind kind = ActivityKind.Internal)
		{
			return ActivitySource.StartActivity(activityName, kind);
		}
		// ================================================================
		// ROOT CHAT REQUEST
		// ================================================================

		public void SetChatRequest(Activity? activity, string sessionId, string agentName, string serviceName, string environment, string prompt)
		{
			if (activity is null)
				return;
			activity.SetTag(Constants.SESSIONID, sessionId);
			activity.SetTag(Constants.AGENTNAME, agentName);
			activity.SetTag(Constants.SERVICENAME, serviceName);
			activity.SetTag(Constants.DEPLOYMENTENVIRONMENT, environment);

			activity.SetTag(Constants.INPUTVALUE, prompt);
			activity.SetTag(Constants.INPUTLENGTH, prompt.Length);

			activity.SetTag("chat.session.id", sessionId);
			activity.SetTag("chat.agent.name", agentName);
		}
		// ================================================================
		// INTENT DETECTION
		// ================================================================

		public void SetIntent(Activity? activity, string intent, double? confidence = null)
		{
			if (activity is null)
				return;
			activity.SetTag("chat.intent", intent);
			if (confidence.HasValue)
			{
				activity.SetTag("chat.intent.confidence", confidence.Value);
			}
		}
		// ================================================================
		// CONVERSATION CONTEXT
		// ================================================================

		public void SetConversationContext(Activity? activity, int previousMessageCount, int currentMessageCount)
		{
			if (activity is null)
				return;

			activity.SetTag(
				"chat.context.previous_message_count",
				previousMessageCount);

			activity.SetTag(
				"chat.context.current_message_count",
				currentMessageCount);
		}

		// ================================================================
		// MCP TOOL DISCOVERY
		// ================================================================

		public void SetToolDiscovery(
			Activity? activity,
			int discoveredToolCount,
			IEnumerable<string>? discoveredToolNames = null)
		{
			if (activity is null)
				return;

			var toolNames = discoveredToolNames?.ToArray()
				?? [];

			activity.SetTag(
				"mcp.discovery.tool_count",
				discoveredToolCount);

			if (toolNames.Length > 0)
			{
				activity.SetTag(
					"mcp.discovery.tool_names",
					string.Join(",", toolNames));
			}
		}

		// ================================================================
		// MCP TOOL SELECTION
		// ================================================================

		public void SetToolSelection(
			Activity? activity,
			IEnumerable<string>? selectedToolNames)
		{
			if (activity is null)
				return;

			var toolNames = selectedToolNames?.ToArray()
				?? [];

			activity.SetTag(
				"mcp.selection.tool_count",
				toolNames.Length);

			activity.SetTag(
				"mcp.selection.tool_names",
				string.Join(",", toolNames));
		}

		// ================================================================
		// LLM METADATA
		// ================================================================

		public void SetLlmMetadata(
			Activity? activity,
			string provider,
			string model,
			string requestType)
		{
			if (activity is null)
				return;

			activity.SetTag(Constants.SPANKIND, Constants.LLM);

			activity.SetTag(
				Constants.LLMPROVIDER,
				provider);

			activity.SetTag(
				Constants.LLMSYSTEM,
				provider);

			activity.SetTag(
				Constants.LLMREQUESTTYPE,
				requestType);

			activity.SetTag(
				"gen_ai.request.model",
				model);
		}

		// ================================================================
		// LLM INPUT
		// ================================================================

		public void SetLlmInput(
			Activity? activity,
			string input,
			string mimeType = "application/json")
		{
			if (activity is null)
				return;

			activity.SetTag(
				Constants.INPUTVALUE,
				input);

			activity.SetTag(
				Constants.INPUTMIMETYPE,
				mimeType);

			activity.SetTag(
				"gen_ai.input.messages",
				input);

			activity.SetTag(
				Constants.INPUTLENGTH,
				input.Length);
		}

		// ================================================================
		// LLM OUTPUT
		// ================================================================

		public void SetLlmOutput(
			Activity? activity,
			string output,
			string mimeType = "application/json")
		{
			if (activity is null)
				return;
			Console.WriteLine(
	$"ARIZE OUTPUT: Activity={activity.DisplayName}, " +
	$"OutputLength={output?.Length}, Output={output}");
			activity.SetTag(
				Constants.OUTPUTVALUE,
				output);
			Console.WriteLine(
	$"ARIZE OUTPUT TAGS SET: {activity.GetTagItem(Constants.OUTPUTVALUE)}");
			activity.SetTag(
				Constants.OUTPUTMIMETYPE,
				mimeType);

			activity.SetTag(
				"gen_ai.output.messages",
				output);

			activity.SetTag(
				Constants.OUTPUTLENGTH,
				output.Length);
		}

		// ================================================================
		// TOKEN USAGE
		// ================================================================

		public void SetTokenUsage(Activity? activity, long? promptTokens, long? completionTokens, long? totalTokens = null)
		{
			if (activity == null)
				return;
			var calculatedTotal = totalTokens ?? (promptTokens.HasValue && completionTokens.HasValue ? promptTokens.Value + completionTokens.Value : (int?)null);
			// Existing custom token tags
			if (promptTokens.HasValue)
				activity.SetTag("llm.token_count.prompt", promptTokens.Value);
			if (completionTokens.HasValue)
				activity.SetTag("llm.token_count.completion", completionTokens.Value);
			if (calculatedTotal.HasValue)
				activity.SetTag("llm.token_count.total", calculatedTotal.Value);
			// Standard GenAI token usage tags
			if (promptTokens.HasValue)
				activity.SetTag("gen_ai.usage.input_tokens", promptTokens.Value);
			if (completionTokens.HasValue)
				activity.SetTag("gen_ai.usage.output_tokens", completionTokens.Value);
			if (calculatedTotal.HasValue)
				activity.SetTag("gen_ai.usage.total_tokens", calculatedTotal.Value);
		}
		// ================================================================
		// LLM MODEL (needed by Arize to look up a cost configuration)
		// ================================================================

		public void SetLlmModel(Activity? activity, string? modelName, string provider, string system)
		{
			if (activity is null)
				return;
			activity.SetTag(Constants.SPANKIND, Constants.LLM);
			activity.SetTag(Constants.LLMPROVIDER, provider);
			activity.SetTag(Constants.LLMSYSTEM, system);
			if (!string.IsNullOrWhiteSpace(modelName))
			{
				activity.SetTag(Constants.LLMMODELNAME, modelName);
				activity.SetTag("gen_ai.response.model", modelName);
			}
		}

		// ================================================================
		// DETAILED TOKEN USAGE (cache + reasoning)
		// ================================================================

		public void SetUsageDetails(Activity? activity, UsageDetails? usage)
		{
			if (activity is null || usage is null)
				return;
			SetTokenUsage(activity, usage.InputTokenCount, usage.OutputTokenCount, usage.TotalTokenCount);
			if (usage.CachedInputTokenCount is long cached)
				activity.SetTag("llm.token_count.prompt_details.cache_read", cached);
			if (usage.ReasoningTokenCount is long reasoning)
				activity.SetTag("llm.token_count.completion_details.reasoning", reasoning);
		}

		// ================================================================
		// LLM COST (USD) - Arize uses these as-is
		// ================================================================

		public void SetLlmCost(Activity? activity, LlmCost? cost)
		{
			if (activity is null || cost is null)
				return;
			activity.SetTag("llm.cost.prompt", (double)cost.Prompt);
			activity.SetTag("llm.cost.completion", (double)cost.Completion);
			activity.SetTag("llm.cost.total", (double)cost.Total);
		}
		// ================================================================
		// MCP TOOL DETAILS
		// ================================================================

		public void SetMcpToolDetails(
			Activity? activity,
			string serverName,
			string toolName)
		{
			if (activity is null)
				return;

			activity.SetTag(
				"mcp.server.name",
				serverName);

			activity.SetTag(
				"mcp.tool.name",
				toolName);

			activity.SetTag(
				Constants.SPANKIND,
				"TOOL");
		}

		// ================================================================
		// MCP TOOL RESULT
		// ================================================================

		public void SetMcpToolResult(
			Activity? activity,
			bool succeeded,
			string? result = null)
		{
			if (activity is null)
				return;

			activity.SetTag(
				"mcp.tool.success",
				succeeded);

			if (!string.IsNullOrWhiteSpace(result))
			{
				activity.SetTag(
					"mcp.tool.result",
					result);

				activity.SetTag(
					"mcp.tool.result.length",
					result.Length);
			}

			if (succeeded)
			{
				activity.SetStatus(ActivityStatusCode.Ok);
			}
			else
			{
				activity.SetStatus(
					ActivityStatusCode.Error,
					"MCP tool execution failed.");
			}
		}

		// ================================================================
		// FINAL CHAT RESPONSE
		// ================================================================

		public void SetChatOutput(
			Activity? activity,
			string? response,
			int responseStatus,
			bool isFallback = false)
		{
			if (activity is null)
				return;

			var output = response ?? string.Empty;

			activity.SetTag(
				Constants.OUTPUTVALUE,
				output);

			activity.SetTag(
				Constants.OUTPUTLENGTH,
				output.Length);

			activity.SetTag(
				Constants.OUTPUTMIMETYPE,
				"text/plain");

			activity.SetTag(
				Constants.RESPONSETYPE,
				responseStatus);

			activity.SetTag(
				Constants.RESPONSEFALLBACK,
				isFallback);

			activity.SetTag(
				"http.response.status_code",
				responseStatus);
		}

		// ================================================================
		// CHAT SUMMARY
		// ================================================================

		public void SetChatSummary(
			Activity? activity,
			string intent,
			IEnumerable<string>? usedToolNames)
		{
			if (activity is null)
				return;

			var tools = usedToolNames?
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToArray() ?? [];

			activity.SetTag(
				"chat.intent",
				intent);

			activity.SetTag(
				Constants.MCPTOOLSCALLED,
				string.Join(",", tools));

			activity.SetTag(
				Constants.MCPTOOLSCOUNT,
				tools.Length);
		}

		// ================================================================
		// ERROR TRACKING
		// ================================================================

		public void SetError(Activity? activity, Exception exception)
		{
			if (activity is null)
				return;
			activity.SetTag(Constants.ERRORTYPE, exception.GetType().FullName);
			activity.SetTag(Constants.ERRORMESSAGE, exception.Message);
			activity.SetStatus(ActivityStatusCode.Error, exception.Message);
			activity.AddEvent(new ActivityEvent("exception", tags: new ActivityTagsCollection
					{
					{ "exception.type", exception.GetType().FullName },
					{ "exception.message", exception.Message },
					{ "exception.stacktrace", exception.StackTrace }
					}));
		}
		// ================================================================
		// SUCCESS STATUS
		// ================================================================
		public void SetSuccess(Activity? activity)
		{
			activity?.SetStatus(ActivityStatusCode.Ok);
		}
		// ================================================================
		// FAILURE STATUS
		// ================================================================
		public void SetFailure(Activity? activity, string? description = null)
		{
			activity?.SetStatus(ActivityStatusCode.Error, description);
		}
		// ================================================================
		// GENERIC STAGE INPUT
		// ================================================================

		public void SetStageInput(Activity? activity, string input, string mimeType = "application/json")
		{
			if (activity is null)
				return;
			activity.SetTag(Constants.INPUTVALUE, input);
			activity.SetTag(Constants.INPUTMIMETYPE, mimeType);
			activity.SetTag(Constants.INPUTLENGTH, input.Length);
		}
		// ================================================================
		// GENERIC STAGE OUTPUT
		// ================================================================

		public void SetStageOutput(Activity? activity, string output, string mimeType = "application/json")
		{
			if (activity is null)
				return;
			activity.SetTag(Constants.OUTPUTVALUE, output);
			activity.SetTag(Constants.OUTPUTMIMETYPE, mimeType);
			activity.SetTag(Constants.OUTPUTLENGTH, output.Length);
		}
	}
}

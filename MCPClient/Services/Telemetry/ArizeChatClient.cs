using ALG.AI.Agentic.Core;
using MCPClient.Interface;
using Microsoft.Extensions.AI;

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace MCPClient.Services.Telemetry
{
	/// <summary>
	/// Chat-client middleware: one OpenInference LLM span per model round-trip with model name,
	/// provider, token usage (incl. cached + reasoning) and USD cost. Covers every service that
	/// injects IChatClient.
	/// </summary>
	public sealed class ArizeChatClient : DelegatingChatClient
	{
		public const string ProviderName = "azure";
		public const string SystemName = "openai";

		private readonly IArizeTracingService _tracing;
		private readonly LlmCostCalculator _costCalculator;
		private readonly bool _captureMessages;
		private readonly ILogger<ArizeChatClient> _logger;
		private readonly string? _defaultModelId;

		public ArizeChatClient(
			IChatClient innerClient,
			IArizeTracingService tracing,
			LlmCostCalculator costCalculator,
			bool captureMessages,
			ILogger<ArizeChatClient> logger)
			: base(innerClient)
		{
			_tracing = tracing;
			_costCalculator = costCalculator;
			_captureMessages = captureMessages;
			_logger = logger;
			_defaultModelId = innerClient.GetService<ChatClientMetadata>()?.DefaultModelId;
		}

		public override async Task<ChatResponse> GetResponseAsync(
			IEnumerable<ChatMessage> messages,
			ChatOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			var messageList = messages as IList<ChatMessage> ?? messages.ToList();
			using var activity = StartLlmActivity(messageList, options, streaming: false);
			try
			{
				var response = await base.GetResponseAsync(messageList, options, cancellationToken);
				Complete(activity, options, response);
				return response;
			}
			catch (Exception ex)
			{
				_tracing.SetError(activity, ex);
				throw;
			}
		}

		public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
			IEnumerable<ChatMessage> messages,
			ChatOptions? options = null,
			[EnumeratorCancellation] CancellationToken cancellationToken = default)
		{
			var messageList = messages as IList<ChatMessage> ?? messages.ToList();
			using var activity = StartLlmActivity(messageList, options, streaming: true);
			var updates = new List<ChatResponseUpdate>();
			var completed = false;

			await using var enumerator = base
				.GetStreamingResponseAsync(messageList, options, cancellationToken)
				.GetAsyncEnumerator(cancellationToken);
			try
			{
				while (true)
				{
					try
					{
						if (!await enumerator.MoveNextAsync())
							break;
					}
					catch (Exception ex)
					{
						_tracing.SetError(activity, ex);
						throw;
					}

					updates.Add(enumerator.Current);
					yield return enumerator.Current;
				}

				Complete(activity, options, updates.ToChatResponse());
				completed = true;
			}
			finally
			{
				// Stopped early: still record whatever usage arrived.
				if (!completed && updates.Count > 0)
				{
					try { Complete(activity, options, updates.ToChatResponse()); }
					catch (Exception ex) { _logger.LogDebug(ex, "Unable to record partial LLM usage."); }
				}
			}
		}

		private Activity? StartLlmActivity(IList<ChatMessage> messages, ChatOptions? options, bool streaming)
		{
			// Name the span after the calling stage, e.g. "IntentClassification.llm".
			var parent = Activity.Current;
			var name = parent is null ? "llm.chat" : $"{parent.DisplayName}.llm";

			var activity = _tracing.StartActivity(name, ActivityKind.Client);
			if (activity is null)
				return null;

			try
			{
				_tracing.SetLlmModel(activity, options?.ModelId ?? _defaultModelId, ProviderName, SystemName);
				// Carry the session id down from the request so every LLM span belongs to the session.
				for (var ancestor = parent; ancestor is not null; ancestor = ancestor.Parent)
				{
					if (ancestor.GetTagItem(Constants.SESSIONID) is string sessionId)
					{
						activity.SetTag(Constants.SESSIONID, sessionId);
						break;
					}
				}
				activity.SetTag(Constants.LLMREQUESTTYPE, Constants.CHATCOMPLETION);
				activity.SetTag("llm.streaming", streaming);
				activity.SetTag(Constants.LLMREQUESTTOOLSCOUNT, options?.Tools?.Count ?? 0);
				activity.SetTag("llm.invocation_parameters", JsonSerializer.Serialize(new
				{
					model = options?.ModelId ?? _defaultModelId,
					temperature = options?.Temperature,
					max_tokens = options?.MaxOutputTokens,
					response_format = options?.ResponseFormat?.GetType().Name,
					tools = options?.Tools?.Select(t => t.Name).ToArray()
				}));

				if (_captureMessages)
					SetInputMessages(activity, messages);
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Unable to capture LLM request telemetry.");
			}

			return activity;
		}

		private void Complete(Activity? activity, ChatOptions? options, ChatResponse response)
		{
			var model = response.ModelId ?? options?.ModelId ?? _defaultModelId;
			var usage = response.Usage;
			var cost = _costCalculator.Calculate(model, usage);

			// The turn's running total, saved with the package search (ChatInputs token counts).
			TurnTokenUsage.Add(usage);

			if (usage is null)
			{
				_logger.LogWarning("LLM usage metadata was not returned. Model={Model}", model);
			}
			else
			{
				_logger.LogInformation(
					"LLM call {Span}: Model={Model}, Input={Input} (cached {Cached}), Output={Output} (reasoning {Reasoning}), Total={Total}, CostUsd={Cost}",
					activity?.DisplayName, model,
					usage.InputTokenCount, usage.CachedInputTokenCount,
					usage.OutputTokenCount, usage.ReasoningTokenCount,
					usage.TotalTokenCount, cost?.Total);
			}

			if (activity is null)
				return;

			try
			{
				_tracing.SetLlmModel(activity, model, ProviderName, SystemName);
				_tracing.SetUsageDetails(activity, usage);
				_tracing.SetLlmCost(activity, cost);
				if (response.FinishReason is { } finishReason)
					activity.SetTag("llm.finish_reason", finishReason.Value);

				if (_captureMessages)
					SetOutputMessages(activity, response);

				_tracing.SetSuccess(activity);
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Unable to capture LLM response telemetry.");
			}
		}

		private static void SetInputMessages(Activity activity, IList<ChatMessage> messages)
		{
			for (var i = 0; i < messages.Count; i++)
			{
				var prefix = $"llm.input_messages.{i}.message";
				activity.SetTag($"{prefix}.role", messages[i].Role.Value);
				var text = messages[i].Text;
				if (!string.IsNullOrEmpty(text))
					activity.SetTag($"{prefix}.content", text);
			}

			var lastUser = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text;
			if (!string.IsNullOrEmpty(lastUser))
			{
				activity.SetTag(Constants.INPUTVALUE, lastUser);
				activity.SetTag(Constants.INPUTMIMETYPE, "text/plain");
			}
		}

		private static void SetOutputMessages(Activity activity, ChatResponse response)
		{
			for (var i = 0; i < response.Messages.Count; i++)
			{
				var message = response.Messages[i];
				var prefix = $"llm.output_messages.{i}.message";
				activity.SetTag($"{prefix}.role", message.Role.Value);
				if (!string.IsNullOrEmpty(message.Text))
					activity.SetTag($"{prefix}.content", message.Text);

				var j = 0;
				foreach (var call in message.Contents.OfType<FunctionCallContent>())
				{
					var callPrefix = $"{prefix}.tool_calls.{j++}.tool_call.function";
					activity.SetTag($"{callPrefix}.name", call.Name);
					activity.SetTag($"{callPrefix}.arguments", JsonSerializer.Serialize(call.Arguments));
				}
			}

			activity.SetTag(Constants.OUTPUTVALUE, response.Text);
			activity.SetTag(Constants.OUTPUTMIMETYPE, "text/plain");
		}
	}
}

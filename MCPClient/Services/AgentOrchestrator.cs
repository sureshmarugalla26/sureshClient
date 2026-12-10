using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.Configurations;
using ALG.AI.Agentic.Core.DTOs.Chat;
using ALG.AI.Agentic.Core.DTOs.Packages;
using MCPClient.API.Intent.Interfaces;
using MCPClient.API.Intent.Models;
//using Package = ALG.AI.Agentic.Core.DTOs.Packages.Package;
using MCPClient.API.Intent.Root;
using MCPClient.API.Interfaces;
// using MCPClient.API.Memory;
using MCPClient.API.Models.Chat;
using MCPClient.API.Models.RegisteredMcpTool;
using MCPClient.API.Services.Advisor;
using MCPClient.API.Services.Diagnostics;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.Services.Resort;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;
using MCPClient.Interface;
using MCPClient.Services.Telemetry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ChatApiResponse = MCPClient.API.Models.Chat.ChatResponse;
using HotelImageResponseDto = ALG.AI.Agentic.Core.DTOs.Models.Resort.HotelImages.HotelImageResponse;
using Package = MCPClient.API.Models.Chat.Package;
using ToolCatalogResult = MCPClient.API.Models.ToolCatalogResult;


namespace MCPClient.API.Services;

public sealed class AgentOrchestrator
{
	private readonly IChatClient _chatClient;
	private readonly McpToolRegistry _toolRegistry;
	private readonly IConversationStateMemory _conversationStateMemory;
	private readonly IConversationStateManager _stateManager;
	private readonly ILogger<AgentOrchestrator> _logger;
	private readonly ArizeSettings _arizeSettings;
	private readonly IArizeTracingService _arizeTracingService;
	private readonly ITurnTimings _turnTimings;
	private static readonly ActivitySource ActivitySource = new(Constants.ACTIVITY_SOURCE_NAME);
	private static readonly ChatResponseEventPublisher EventPublisher = new();

	public AgentOrchestrator(IChatClient chatClient, McpToolRegistry toolRegistry, IConversationStateMemory conversationStateMemory, IConversationStateManager stateManager, ILogger<AgentOrchestrator> logger, IOptions<ArizeSettings> arizeOptions, ITurnTimings turnTimings, IArizeTracingService arizeTracingService, TimeProvider? timeProvider = null, IOptions<PackageSearchSettings>? searchOptions = null, IPackageAdvisor? advisor = null, IOptions<PackageAdvisorSettings>? advisorOptions = null)
	{
		_advisor = advisor ?? NullPackageAdvisor.Instance;
		_advisorEnabled = advisorOptions?.Value.Enabled == true;
		_timeProvider = timeProvider ?? TimeProvider.System;
		_includePastDepartures = searchOptions?.Value.IncludePastDepartures == true;
		_chatClient = chatClient;
		_toolRegistry = toolRegistry;
		_stateManager = stateManager;
		_conversationStateMemory = conversationStateMemory;
		_logger = logger;

		_arizeSettings = arizeOptions.Value;
		_turnTimings = turnTimings;
		_arizeTracingService = arizeTracingService;
	}

	private readonly TimeProvider _timeProvider;
	private readonly IPackageAdvisor _advisor;
	private readonly bool _advisorEnabled;

	// Local testing on stale inventory only (PackageSearchSettings).
	private readonly bool _includePastDepartures;

	private DateOnly Today() => DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);


	private List<Package> ExtractPackageData(List<FunctionResultContent> toolResults)
	{
		var result = new List<Package>();
		foreach (var toolResult in toolResults)
		{
			try
			{
				if (toolResult.Result is not TextContent textContent)
				{
					continue;
				}
				var json = textContent.Text;
				if (string.IsNullOrWhiteSpace(json))
				{
					continue;
				}
				_logger.LogInformation(
					"PACKAGE MCP RESPONSE: {Json}",
					json);
				using var document = JsonDocument.Parse(json);
				var root = document.RootElement;
				if (root.ValueKind != JsonValueKind.Array)
				{
					continue;
				}
				var packageResults = JsonSerializer.Deserialize<List<Package>>(root.GetRawText(), new JsonSerializerOptions
				{
					PropertyNameCaseInsensitive = true
				});

				if (packageResults is null ||
					packageResults.Count == 0)
				{
					continue;
				}

				foreach (var package in packageResults)
				{
					if (package is null)
					{
						continue;
					}

					if (string.IsNullOrWhiteSpace(package.HotelCode) &&
						string.IsNullOrWhiteSpace(package.HotelName) &&
						string.IsNullOrWhiteSpace(package.DestinationCode))
					{
						continue;
					}

					result.Add(package);

					_logger.LogInformation(
						"PACKAGE ADDED: Hotel={HotelName}, HotelCode={HotelCode}, Destination={DestinationCode}",
						package.HotelName,
						package.HotelCode,
						package.DestinationCode);
				}
			}
			catch (JsonException ex)
			{
				_logger.LogWarning(
					ex,
					"Unable to extract Package MCP result.");
			}
		}

		return result;
	}


	public Task<ChatApiResponse> HandleAsync(
		string sessionId,
		string prompt,
		string origin,
		ChatRequest chatRequest,
		CancellationToken cancellationToken = default)
	{
		return HandleAsync(
			sessionId,
			prompt,
			origin,
			chatRequest,
			new NullChatEventSink(),
			cancellationToken);
	}

	public async Task<ChatApiResponse> HandleAsync(
		string sessionId,
		string prompt,
		string origin,
		ChatRequest chatRequest,
		IChatEventSink sink,
		CancellationToken cancellationToken)
	{
		// One timing line per turn, on success and failure (spec 0003 §4.3).
		var turnIntent = new StrongBox<UserIntent?>();
		var turnStopwatch = Stopwatch.StartNew();

		try
		{
			return await HandleTurnAsync(
				sessionId,
				prompt,
				origin,
				chatRequest,
				sink,
				turnIntent,
				cancellationToken);
		}
		finally
		{
			_logger.LogInformation(
				"Shelly turn timing. SessionId={SessionId}, Intent={Intent}, TotalMs={TotalMs}, Steps={Steps}",
				LogSafe.Clean(sessionId),
				LogSafe.Clean(turnIntent.Value?.ToString()) ?? "unknown",
				turnStopwatch.ElapsedMilliseconds,
				LogSafe.Clean(_turnTimings.Format()));
		}
	}


	private async Task<ChatApiResponse> HandleTurnAsync(
		string sessionId,
		string prompt,
		string origin,
		ChatRequest chatRequest,
		IChatEventSink sink,
		StrongBox<UserIntent?> turnIntent,
		CancellationToken cancellationToken)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
		ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
		ArgumentException.ThrowIfNullOrWhiteSpace(origin);
		ArgumentNullException.ThrowIfNull(sink);

		using var rootActivity = _arizeTracingService.StartActivity(Constants.MAINCHATCOMPLETIONACTIVITY, ActivityKind.Server);
		_arizeTracingService.SetChatRequest(rootActivity, sessionId, Constants.SHELLY, _arizeSettings.ServiceName, _arizeSettings.Environment, prompt);
		_logger.LogInformation("Agent request started. SessionId={SessionId}, Origin={Origin}", LogSafe.Clean(sessionId), LogSafe.Clean(origin));
		await sink.StatusAsync("intent", null, cancellationToken);
		await sink.StepStartedAsync(ChatStepKinds.UnderstandId, ChatStepKinds.Understand, null, cancellationToken);

		ChatApiResponse response;

		try
		{
			response = await HandleCoreAsync(
				sessionId,
				prompt,
				origin,
				chatRequest,
				sink,
				rootActivity,
				turnIntent,
				cancellationToken);
		}
		catch (Exception ex)
		{
			_arizeTracingService.SetError(rootActivity, ex);
			throw;
		}

		// Spec 0014: every orchestrator reply - including the package early return - carries the one
		// session origin, before the stream events, the saved history and done are built from it.
		response.Data.SelectedOrg = _conversationStateMemory.Get(sessionId)?.OriginCode;

		try
		{
			rootActivity?.SetTag(
				Constants.OUTPUTVALUE,
				JsonSerializer.Serialize(response.Data));

			rootActivity?.SetTag(
				Constants.OUTPUTMIMETYPE,
				Constants.APPLICATIONJSON);

			rootActivity?.SetTag(
				Constants.RESPONSETYPE,
				response.Status);

			rootActivity?.SetStatus(ActivityStatusCode.Ok);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Unable to capture final chat response telemetry.");
		}

		try
		{
			await EventPublisher.PublishAsync(
				response,
				sink,
				cancellationToken);

			// Closing sweep: completes the answer step and any lookup whose result never came.
			await sink.CompleteOpenStepsAsync(cancellationToken);

			// A streamed turn whose client has gone is not saved; the prompt route saves regardless.
			if (sink.IsStreaming)
			{
				cancellationToken.ThrowIfCancellationRequested();

				if (sink.IsFaulted)
				{
					throw new OperationCanceledException(
						"The chat event stream is no longer writable.");
				}
			}

			// ================================================================
			// SAVE CONVERSATION
			// ================================================================

			// The saved copy leaves out each package's excursions and the resort content (they would crowd
			// later hotels out of the 6,000-character history window); the reply and stream keep them.
			SaveConversation(
				sessionId,
				prompt,
				SavedChatHistory.Serialize(response));

			await sink.CompleteAsync(
				"done",
				ChatResponseEventPublisher.CreateDonePayload(response, sink.Steps),
				cancellationToken);
		}
		catch (Exception ex)
		{
			rootActivity?.SetTag(
				Constants.ERRORTYPE,
				ex.GetType().FullName);

			rootActivity?.SetStatus(
				ActivityStatusCode.Error,
				ex.Message);

			throw;
		}

		return response;
	}

	private async Task<ChatApiResponse> HandleCoreAsync(
		string sessionId,
		string prompt,
		string origin,
		ChatRequest chatRequest,
		IChatEventSink sink,
		Activity? rootActivity,
		StrongBox<UserIntent?> turnIntent,
		CancellationToken cancellationToken)
	{
		// ================================================================
		// 1. LOAD ROOT CONVERSATION STATE
		// ================================================================

		var conversationStateMemory =
			_conversationStateMemory.Get(sessionId)
			?? new ConversationState
			{
				SessionId = sessionId
			};

		_logger.LogInformation(
			"Loaded root conversation state. SessionId={SessionId}, Intent={Intent}, MessageCount={MessageCount}",
			LogSafe.Clean(sessionId),
			conversationStateMemory.Intent,
			conversationStateMemory.Messages.Count);

		// ================================================================
		// 2. BUILD CONVERSATION STATE
		// ================================================================

		var stateInputs = MCPClient.API.Models.ChatRequestInputs.From(chatRequest);
		var build = await TraceStageAsync("BuildConversationState", new
		{
			SessionId = sessionId,
			Prompt = prompt,
			Origin = origin,
			Inputs = stateInputs
		}, () => _stateManager.BuildStateAsync(sessionId, prompt, origin, stateInputs, sink, cancellationToken));

		var conversationState = build.State;
		_arizeTracingService.SetIntent(rootActivity, conversationState.Intent.ToString(), conversationState.IntentConfidence);
		_arizeTracingService.SetConversationContext(rootActivity, conversationStateMemory.Messages.Count, conversationState.Messages.Count);
		turnIntent.Value = conversationState.Intent;

		IReadOnlyList<RegisteredMcpTool> registeredTools = [];
		object? packageResult = null;
		PackageAvailability.Found? availability = null;
		List<Package>? nearbyPackages = null;
		string followUpQuestions = string.Empty;
		var followupOptins = new List<FollowupOptions>();
		Microsoft.Extensions.AI.ChatResponse? response = null;

		// ================================================================
		// PROTECTED REGION (spec 0003 C3): from here to the end of call D, a
		// failure first waits for a deferred Resort/Menu extraction, so its
		// state writes finish before the turn ends; the original exception
		// then propagates.
		// ================================================================

		try
		{
			_logger.LogInformation(
				"Conversation state built. SessionId={SessionId}, Intent={Intent}, IntentConfidence={IntentConfidence}",
				LogSafe.Clean(sessionId),
				conversationState.Intent,
				conversationState.IntentConfidence);

			// GreetingResponse? greetingResponse = null;
			// if (conversationState.Intent == UserIntent.Greeting)
			// {
			//     greetingResponse = conversationState.GreetingResponse;

			// }

			// ================================================================
			// 3. MCP TOOLS: fetched from the shared catalog only on the paths
			//    that use them (package ready, call D) — spec 0003 C1
			// ================================================================

			// ================================================================
			// 4. PACKAGE CONVERSATION
			// ================================================================


			if (conversationState.Intent == UserIntent.Package && conversationState.PackageState != null)
			{
				var packageState =
					conversationState.PackageState;

				_logger.LogInformation(
					"Package conversation state built. " +
					"SessionId={SessionId}, Mode={Mode}, FilledArguments={FilledArguments}",
					LogSafe.Clean(sessionId),
					packageState.Mode,
					packageState.FilledArguments);

				// ------------------------------------------------------------
				// PACKAGE STATE NOT READY
				// ------------------------------------------------------------

				if (!packageState.ReadyForMcp)
				{
					_logger.LogInformation(
						"Package arguments incomplete. Missing: {MissingArguments}",
						string.Join(
							", ",
							packageState.MissingArguments));


					string? askedField = null;

					if (!string.IsNullOrWhiteSpace(packageState.FollowUpQuestion))
					{
						(followUpQuestions, followupOptins) =
							FollowUpQuestionParser.Parse(
								packageState.FollowUpQuestion);

						// Spec 0005 E17: read call C's field before the raw output is overwritten.
						askedField =
							FollowUpQuestionParser.ParseField(
								packageState.FollowUpQuestion);

						packageState.FollowUpQuestion = followUpQuestions;
					}

					// Spec 0005: resolved here from what this branch just parsed; it never reads
					// or writes ConversationState.FollowUpComponent.
					var packageFollowUpComponent =
						FollowUpComponentResolver.Resolve(
							packageState,
							followUpQuestions,
							followupOptins,
							askedField);

					// Spec 0005 E19: no user text and no raw call C output.
					_logger.LogInformation(
						"Follow-up component resolved. SessionId={SessionId}, Site={Site}, AskedField={AskedField}, Recognised={Recognised}, SuggestionCd={SuggestionCd}",
						LogSafe.Clean(sessionId),
						"earlyReturn",
						LogSafe.Clean(askedField),
						FollowUpFields.IsRecognised(askedField),
						LogSafe.Clean(packageFollowUpComponent?.SuggestionCd) ?? "none");

					var packageFollowUpResponse =
							new ChatResponseData
							{
								User = prompt,
								Assistant = followUpQuestions,

								Disclaimer = string.Empty,

								FollowUpQuestion = followUpQuestions,

								FollowupOptions = followupOptins,

								FollowUpComponent = packageFollowUpComponent,

								Packages = new List<Package>(),
								RestaurantMenu = new List<RestaurantMenu>(),
								HotelImages = new()
							};

					ChatApiResponse packageFollowUpApiResponse;

					//if (packageState.FilledArguments > 3)
					//{
					packageFollowUpApiResponse =
					   new ChatApiResponse
					   {
						   Status = 200,
						   ErrorMessage = null,
						   Data = packageFollowUpResponse
					   };
					//}
					//else
					//{
					//    packageFollowUpApiResponse =
					//        new ChatApiResponse
					//        {
					//            Status = 200,
					//            ErrorMessage = null,
					//            Data = null
					//        };
					//}

					// Saved by HandleAsync after the events are published.
					return packageFollowUpApiResponse;
				}

				// ------------------------------------------------------------
				// PACKAGE STATE IS READY
				// ------------------------------------------------------------

				_logger.LogInformation(
					"Package state is ready. " +
					"Preparing GetSuggestionPackages MCP call. SessionId={SessionId}",
					LogSafe.Clean(sessionId));

				var chatInputs =
					BuildPackageChatInputs(packageState, Today(), monthWindow: !_includePastDepartures);

				// The model tokens this turn has used so far, saved by MCPServer with the response.
				chatInputs.InputTokenCount = TurnTokenUsage.InputTokens;
				chatInputs.OutputTokenCount = TurnTokenUsage.OutputTokens;

				_logger.LogInformation(
					"Built ChatInputs for Packages MCP. " +
					"SessionId={SessionId}, Origin={Origin}, " +
					"Destination={Destination}, DestinationCode={DestinationCode}, " +
					"Month={Month}, DepartureDate={DepartureDate}, Nights={Nights}",
					chatInputs.SessionId,
					chatInputs.Origin,
					chatInputs.Destination,
					chatInputs.DestinationCode,
					chatInputs.Month,
					chatInputs.DepartureDate,
					chatInputs.Nights);

				// ------------------------------------------------------------
				// FIND GET SUGGESTION PACKAGES
				// ------------------------------------------------------------

				registeredTools =
					await GetToolCatalogAsync(
						cancellationToken);

				var packageTool =
					registeredTools.FirstOrDefault(x =>
						string.Equals(
							x.ToolName,
							"GetSuggestionPackages",
							StringComparison.OrdinalIgnoreCase));

				if (packageTool == null)
				{
					_logger.LogError(
						"GetSuggestionPackages MCP tool was not found. " +
						"SessionId={SessionId}",
						LogSafe.Clean(sessionId));

					throw new InvalidOperationException(
						"GetSuggestionPackages MCP tool was not found.");
				}

				// ------------------------------------------------------------
				// BUILD PACKAGE MCP ARGUMENTS
				// ------------------------------------------------------------

				var packageArguments =
					new AIFunctionArguments
					{
						["request"] = chatRequest,
						["chatInputs"] = chatInputs
					};

				// ------------------------------------------------------------
				// DIRECT PACKAGE MCP INVOCATION
				// ------------------------------------------------------------

				_logger.LogInformation(
					"Invoking GetSuggestionPackages MCP tool directly. " +
					"SessionId={SessionId}",
					LogSafe.Clean(sessionId));

				await sink.StatusAsync("searching", null, cancellationToken);
				await sink.StepStartedAsync(ChatStepKinds.SearchId, ChatStepKinds.Search, null, cancellationToken);

				using (_turnTimings.Measure(TurnSteps.PackageSearch))
				{
					packageResult =
						await packageTool.Tool.InvokeAsync(
							packageArguments,
							cancellationToken);
				}

				_logger.LogInformation(
					"GetSuggestionPackages MCP tool completed. " +
					"SessionId={SessionId}, ResultType={ResultType}",
					LogSafe.Clean(sessionId),
					LogSafe.Clean(packageResult?.GetType().Name) ?? "null");

				_logger.LogInformation(
					"Extracted Package data = {packageResult}",
					packageResult);

				// Nothing matched: look for what nearby is available, so the reply can offer it.
				if (ExtractPackageData(packageResult).Count == 0)
				{
					availability = await FindAvailabilityAsync(packageTool, chatRequest, chatInputs, cancellationToken);
				}
			}

			// ================================================================
			// 7. BUILD LLM MESSAGES
			// ================================================================

			var messages =
				BuildConversationMessages(
					conversationState,
					prompt,
					// Spec 0010: a carried General turn tells call D which trip is in progress.
					build.OfferBridge
						? ConversationResume.TripContext(conversationState.PackageState, conversationState.FollowupOptions)
						: null);

			// ================================================================
			// 8. EXECUTION PATH
			//
			// PACKAGE:
			//     Direct GetSuggestionPackages invocation
			//
			// OTHER INTENTS:
			//     Dynamic MCP invocation through IChatClient
			// ================================================================

			// A side question with a fixed answer (a passport question during a trip) needs no model.
			if (conversationState.Intent is not (UserIntent.Package or UserIntent.Greeting or UserIntent.OutOfScope or UserIntent.ServiceRedirect or UserIntent.OriginChange)
				&& conversationState.FixedAnswer is null)
			{
				registeredTools =
					await GetToolCatalogAsync(
						cancellationToken);

				var tools =
					registeredTools
						.Select(x => x.Tool)
						.Cast<AITool>()
						.ToList();

				var chatOptions =
					new ChatOptions
					{
						Tools = tools
					};

				_logger.LogInformation(
					"Sending request to LLM with {ToolCount} available MCP tools. " +
					"SessionId={SessionId}",
					tools.Count,
					LogSafe.Clean(sessionId));

				using var llmActivity =
					ActivitySource.StartActivity(
						Constants.GETOPENAIRESPONSEACTIVITY,
						ActivityKind.Client);

				llmActivity?.SetTag(
					Constants.SPANKIND,
					Constants.LLM);

				llmActivity?.SetTag(
					Constants.LLMPROVIDER,
					Constants.AZUREOPENAI);

				llmActivity?.SetTag(
					Constants.LLMSYSTEM,
					Constants.AZUREOPENAI);

				llmActivity?.SetTag(
					Constants.LLMREQUESTTYPE,
					Constants.CHATCOMPLETION);

				try
				{
					var llmInput = JsonSerializer.Serialize(
						messages
							.Where(message =>
								!string.Equals(
									message.Role.ToString(),
									"system",
									StringComparison.OrdinalIgnoreCase))
							.Select(message => new
							{
								role = message.Role.ToString(),

								content = message.Contents
									.OfType<TextContent>()
									.Select(content => content.Text)
									.ToArray(),

								toolCalls = message.Contents
									.OfType<FunctionCallContent>()
									.Select(function => new
									{
										name = function.Name,
										arguments = function.Arguments
									})
									.ToArray(),

								contentTypes = message.Contents
									.Select(content => content.GetType().Name)
									.Distinct()
									.ToArray()
							}));

					llmActivity?.SetTag(Constants.INPUTVALUE, llmInput);
					llmActivity?.SetTag(Constants.INPUTMIMETYPE, Constants.APPLICATIONJSON);
					llmActivity?.SetTag("gen_ai.input.messages", llmInput);
				}
				catch (Exception ex)
				{
					_logger.LogWarning(ex, "Unable to capture LLM input telemetry.");
				}

				try
				{
					using (_turnTimings.Measure(TurnSteps.AnswerModel))
					{
						response =
							sink.IsStreaming
								? await StreamingChatCall.GetAsync(
									_chatClient,
									messages,
									chatOptions,
									sink,
									cancellationToken)
								: await _chatClient.GetResponseAsync(
									messages,
									chatOptions,
									cancellationToken);
					}

					var llmOutput =
						JsonSerializer.Serialize(
							response.Messages.Select(message => new
							{
								role = message.Role.ToString(),

								content =
									message.Contents
										.OfType<TextContent>()
										.Select(content => content.Text)
										.ToArray(),

								toolCalls =
									message.Contents
										.OfType<FunctionCallContent>()
										.Select(function => new
										{
											name = function.Name,
											arguments = function.Arguments
										})
										.ToArray(),

								contentTypes =
									message.Contents
										.Select(content =>
											content.GetType().Name)
										.Distinct()
										.ToArray()
							}));

					llmActivity?.SetTag(
						Constants.OUTPUTVALUE,
						llmOutput);

					llmActivity?.SetTag(
						Constants.OUTPUTMIMETYPE,
						Constants.APPLICATIONJSON);

					llmActivity?.SetTag(
						"gen_ai.output.messages",
						llmOutput);

					llmActivity?.SetTag(
						Constants.OUTPUTLENGTH,
						response.Text?.Length ?? 0);

					llmActivity?.SetStatus(
						ActivityStatusCode.Ok);
				}
				catch (Exception ex)
				{
					llmActivity?.SetTag(
						Constants.ERRORTYPE,
						ex.GetType().FullName);

					llmActivity?.SetTag(
						Constants.ERRORMESSAGE,
						ex.Message);

					llmActivity?.SetStatus(
						ActivityStatusCode.Error,
						ex.Message);

					rootActivity?.SetTag(
						Constants.ERRORTYPE,
						ex.GetType().FullName);

					rootActivity?.SetStatus(
						ActivityStatusCode.Error,
						ex.Message);

					throw;
				}
			}
		}
		catch
		{
			await DeferredExtractionRunner.ObserveAfterFailureAsync(build, _logger, sessionId);
			throw;
		}

		// ================================================================
		// DEFERRED EXTRACTION: awaited right after call D, on the turn's own
		// flow, which then sends tripDetails.done (outside the region above,
		// so its own failure (D5) propagates without the Warning).
		// ================================================================

		using (build.IsDeferred ? _turnTimings.Measure(TurnSteps.DeferredWait) : null)
		{
			await DeferredExtractionRunner.CompleteAsync(build, sink, cancellationToken);
		}

		// ================================================================
		// 5. RESORT STATE LOGGING
		// ================================================================

		if (conversationState.Intent == UserIntent.Resort &&
			conversationState.ResortState != null && conversationState.Intent != UserIntent.Greeting)
		{
			var resortState =
				conversationState.ResortState;

			_logger.LogInformation(
				"Resort conversation state built. " +
				"SessionId={SessionId}, FilledArguments={FilledArguments}",
				LogSafe.Clean(sessionId),
				resortState.FilledArguments);
		}

		// ================================================================
		// 6. RESTAURANT MENU STATE LOGGING
		// ================================================================

		if (conversationState.Intent == UserIntent.RestaurantMenu &&
			conversationState.RestaurantMenuState != null && conversationState.Intent != UserIntent.Greeting)
		{
			var restaurantMenuState =
				conversationState.RestaurantMenuState;

			_logger.LogInformation(
				"Restaurant Menu conversation state built. " +
				"SessionId={SessionId}, FilledArguments={FilledArguments}",
				LogSafe.Clean(sessionId),
				restaurantMenuState.FilledArguments);
		}

		// ================================================================
		// 9. DETERMINE USED TOOLS
		// ================================================================

		var usedToolNames =
			new List<string>();

		var toolResults =
			new List<FunctionResultContent>();

		// ------------------------------------------------------------
		// OTHER MCP INTENTS
		// ------------------------------------------------------------

		if (response != null)
		{
			usedToolNames =
				response.Messages
					.SelectMany(message => message.Contents)
					.OfType<FunctionCallContent>()
					.Select(content => content.Name)
					.Distinct(StringComparer.OrdinalIgnoreCase)
					.ToList();

			toolResults =
				response.Messages
					.SelectMany(message => message.Contents)
					.OfType<FunctionResultContent>()
					.ToList();
		}

		// ------------------------------------------------------------
		// PACKAGE INTENT
		// ------------------------------------------------------------

		if (conversationState.Intent == UserIntent.Package)
		{
			usedToolNames.Add("GetSuggestionPackages");

			usedToolNames =
				usedToolNames
					.Distinct(StringComparer.OrdinalIgnoreCase)
					.ToList();
		}

		_logger.LogInformation(
			"MCP tools used: {ToolNames}",
			usedToolNames.Count > 0
				? string.Join(", ", usedToolNames)
				: "None");

		// ================================================================
		// 10. PROCESSED MCP TOOLS
		// ================================================================

		var processedTools =
			new List<ProcessedToolResponse>();

		foreach (var toolName in usedToolNames)
		{
			var matchingTools =
				registeredTools
					.Where(x =>
						string.Equals(
							x.ToolName,
							toolName,
							StringComparison.OrdinalIgnoreCase))
					.ToList();

			foreach (var tool in matchingTools)
			{
				processedTools.Add(
					new ProcessedToolResponse
					{
						Server = tool.ServerName,
						Tool = tool.ToolName
					});

				_logger.LogInformation(
					"PROCESSED MCP TOOL: Server={ServerName}, Tool={ToolName}",
					tool.ServerName,
					tool.ToolName);
			}
		}

		processedTools =
			processedTools
				.GroupBy(
					x => $"{x.Server}|{x.Tool}",
					StringComparer.OrdinalIgnoreCase)
				.Select(x => x.First())
				.ToList();

		// ================================================================
		// 11. CAPABILITY FLAGS
		// ================================================================

		var isPowerReviewToolUsed =
			usedToolNames.Any(toolName =>
				toolName.Contains(
					"PowerReview",
					StringComparison.OrdinalIgnoreCase));

		var isResortToolUsed =
			usedToolNames.Any(toolName =>
				string.Equals(
					toolName,
					"GetResortContent",
					StringComparison.OrdinalIgnoreCase));

		var isRestaurantMenuToolUsed =
			usedToolNames.Any(toolName =>
				string.Equals(
					toolName,
					"get_restaurant_menu",
					StringComparison.OrdinalIgnoreCase));

		var isHotelImageToolUsed =
			usedToolNames.Any(toolName =>
				string.Equals(
					toolName,
					"GetHotelImages",
					StringComparison.OrdinalIgnoreCase));

		var isPackageToolUsed =
			usedToolNames.Any(toolName =>
				string.Equals(
					toolName,
					"GetSuggestionPackages",
					StringComparison.OrdinalIgnoreCase));

		// ================================================================
		// 12. STRUCTURED DATA
		// ================================================================

		var powerPackages =
			new List<PowerReviewPackage>();

		var fellBack = false;
		var packages =
			new List<Package>();

		Dictionary<string, JsonElement>? resortContent = null;

		var isPackagesExist = true;

		var menus =
			new List<RestaurantMenu>();

		HotelImageResponseDto? hotelImageResponse = null;

		// ================================================================
		// 13. EXTRACT PACKAGE DATA
		// ================================================================

		if (isPackageToolUsed)
		{
			_logger.LogInformation(
				"Extracting GetSuggestionPackages response.");

			packages = ExtractPackageData(packageResult, out isPackagesExist);



			// Never a trip that has already left (the search's month filter has no year), and the
			// facet filters the search does not apply strictly.
			if (conversationState.Intent == UserIntent.Package)
			{
				if (!_includePastDepartures)
				{
					packages = PackageAvailability.Upcoming(packages, Today()).ToList();
				}

				packages = PackageRefinements.Narrow(packages, conversationState.PackageState, out fellBack).ToList();
			}

			_logger.LogInformation(
				"Extracted {Count} Package records.",
				packages.Count);
		}

		// ================================================================
		// 14. EXTRACT POWER REVIEW
		// ================================================================

		if (isPowerReviewToolUsed)
		{
			_logger.LogInformation(
				"Extracting Power Review MCP response.");

			powerPackages =
				ExtractPowerReviewData(
					toolResults);
		}

		// ================================================================
		// 15. EXTRACT RESORT CONTENT
		// ================================================================

		if (isResortToolUsed)
		{
			_logger.LogInformation(
				"Extracting Resort Content MCP response.");

			resortContent =
				ExtractResortContentData(
					toolResults);
		}

		// ================================================================
		// 16. EXTRACT HOTEL IMAGES
		// ================================================================

		if (isHotelImageToolUsed)
		{
			_logger.LogInformation(
				"Extracting Hotel Image MCP response.");

			hotelImageResponse =
				ExtractHotelImageData(
					toolResults);
		}

		// ================================================================
		// 17. EXTRACT RESTAURANT MENU
		// ================================================================

		if (isRestaurantMenuToolUsed)
		{
			_logger.LogInformation(
				"Extracting Restaurant Menu MCP response.");

			menus =
				ExtractMenuData(
					toolResults);
		}

		// ================================================================
		// 18. LLM ANSWER
		//
		// Package has no LLM response because MCP was invoked directly.
		// ================================================================

		string answer =
			"I was unable to generate a response.";

		// Spec 0010: call D's raw text, read again for the optional next step.
		var jsonResult = string.Empty;

		// Spec 0013: a ServiceRedirect turn answers with its fixed reply, as OutOfScope does; so does an OriginChange turn (spec 0014).
		if (conversationState.Intent is UserIntent.Greeting or UserIntent.OutOfScope or UserIntent.ServiceRedirect or UserIntent.OriginChange)
		{
			answer =
				conversationState.GreetingResponse?.SummaryMessage
				?? "Welcome! Great to have you here.";
		}
		else if (conversationState.Intent == UserIntent.Package && packages.Count > 0)
		{
			// What was found, and - unless a question is still pending ("How many nights?") -
			// facets from these results to narrow them.
			var (summary, refineQuestion, refineOptions) =
				PackageRefinements.Build(packages, conversationState.PackageState);
			answer = summary;

			if (_advisorEnabled)
			{
				await sink.StepCompletedAsync(ChatStepKinds.SearchId, ChatStepDetails.Search(packages.Count, conversationState.PackageState?.ReadyForMcp == true ? packages.Count : 0), cancellationToken);
				await sink.AnswerStartingAsync(cancellationToken);
				using var advise = _turnTimings.Measure(TurnSteps.Advise);
				answer = await _advisor.AdviseAsync(AdvisorInput.From(packages, conversationState.PackageState, fellBack, summary), cancellationToken) ?? summary;
			}

			if (string.IsNullOrEmpty(conversationState.FollowUpQuestion))
			{
				conversationState.FollowUpQuestion = refineQuestion;
				conversationState.FollowupOptions = refineOptions;
				conversationState.FollowUpComponent = null;
			}
		}
		else if (conversationState.Intent == UserIntent.Package)
		{
			// No dead end: say what was searched and offer the changes most likely to find something.
			(answer, conversationState.FollowUpQuestion, conversationState.FollowupOptions) =
				PackageNoResults.Build(conversationState.PackageState, availability);
			conversationState.FollowUpComponent = null;

			// What is available nearby is shown, not just described.
			if (availability?.Packages.Count > 0)
			{
				nearbyPackages = availability.Packages.ToList();
			}
		}
		else if (conversationState.FixedAnswer is { } fixedAnswer)
		{
			answer = fixedAnswer;
		}
		else
		{
			jsonResult =
				response?.Text?.Trim()
				?? string.Empty;

			_logger.LogInformation(
				"LLM RAW RESPONSE: {Response}",
				jsonResult);

			(answer, _) =
				LlmAnswerParser.Parse(
					jsonResult,
					_logger);
		}

		// Spec 0014: a searched trip searched again from a new origin or to a new destination says so first.
		if (conversationState.Intent == UserIntent.Package && !string.IsNullOrEmpty(conversationState.TripChangeNote))
		{
			answer = $"{conversationState.TripChangeNote} {answer}";
		}

		// The hotel image tool writes its own reply for the images it returns.
		if (isHotelImageToolUsed && !string.IsNullOrWhiteSpace(hotelImageResponse?.AssistantReply))
		{
			answer = hotelImageResponse.AssistantReply;
		}

		// ================================================================
		// A resort answer offers more about that resort, not the previous turn's package chips.
		var resortOverrideRan = false;

		if (isResortToolUsed && ResortQuestions.FollowUpsFor(resortContent, prompt) is { } resortFollowUps)
		{
			conversationState.FollowUpQuestion = resortFollowUps.Question;
			conversationState.FollowupOptions = resortFollowUps.Options.Select(option => new FollowupOptions { Question = option }).ToList();
			conversationState.FollowUpComponent = null;
			resortOverrideRan = true;
		}

		// Spec 0010 step 7: a General turn that carried the package flow. Resort chips are never read
		// as package answers, and the fallback answer gets no closing and no chip.
		var offerStartNewTrip = build.OfferStartNewTrip && conversationState.Intent is UserIntent.Greeting or UserIntent.OutOfScope or UserIntent.ServiceRedirect;

		if (build.OfferBridge)
		{
			if (resortOverrideRan)
			{
				conversationState.ResumesPackage = false;
			}
			else if (answer != LlmAnswerParser.FallbackAnswer)
			{
				var (closing, bridgeOffered, fallbackReason) = ConversationResume.ChooseClosing(conversationState, jsonResult);

				if (fallbackReason is not null)
				{
					_logger.LogDebug("Next step fallback. SessionId={SessionId}, Reason={Reason}", LogSafe.Clean(sessionId), LogSafe.Clean(fallbackReason));
				}

				if (closing is not null)
				{
					answer += "\n\n" + closing;

					if (sink.HasSentDelta)
					{
						await sink.DeltaAsync("\n\n" + closing, cancellationToken);
					}
				}

				conversationState.BridgeOffered = bridgeOffered;
				offerStartNewTrip = build.OfferStartNewTrip;
			}
		}

            // 19. FINAL STRUCTURED RESPONSE
            // ================================================================
            // The search ran because the package state was ready; its results are shown. (Counting
            // filled arguments hid 15 Punta Cana packages: a destination by name had no code to count.)
            var isPackageReady = conversationState.PackageState?.ReadyForMcp == true;

            // A static (ServiceRedirect) or OutOfScope reply stands alone: no follow-up question, options
            // or component on the response. The stored follow-up is kept, so the trip still resumes.
            // With no trip, an OutOfScope reply (or a passport answer) leads back to packages with the trending destinations.
            var showsFollowUps = conversationState.Intent is not (UserIntent.OutOfScope or UserIntent.ServiceRedirect)
                || (conversationState.Intent is UserIntent.OutOfScope or UserIntent.ServiceRedirect
                    && string.Equals(conversationState.FollowUpQuestion, ConversationResume.TrendingQuestion, StringComparison.Ordinal));

            var responseData =
                new ChatResponseData
                {
                    User = prompt,

				Assistant = answer,

                    FollowUpQuestion =
                        showsFollowUps
                            ? conversationState.FollowUpQuestion ?? string.Empty
                            : string.Empty,

                    // The chip is on the response only; the stored list is the live cached object.
                    FollowupOptions =
                        !showsFollowUps
                            ? new List<FollowupOptions>()
                            : offerStartNewTrip
                                ? ConversationResume.WithStartNewTrip(conversationState.FollowupOptions)
                                : conversationState.FollowupOptions
                                    ?? new List<FollowupOptions>(),

                    FollowUpComponent =
                        showsFollowUps
                            ? conversationState.FollowUpComponent
                            : null,
                    Packages =
                        isPackageReady
                            ? nearbyPackages ?? packages
                            : [],

				// The banner over alternatives; absent on real matches.
				PackagesNote =
					isPackageReady && nearbyPackages is not null
						? availability?.Note
						: isPackageReady && !isPackagesExist && packages.Count > 0
							? "Closest matches for your dates"
							: null,

				PowerPackages = powerPackages,

				RestaurantMenu = menus,

				ResortContent = resortContent,

				HotelImages =
					hotelImageResponse?.HotelImages
					?? new(),

				IsPowerReviewFlag =
					isPowerReviewToolUsed
						? "true"
						: "false",

				IsResortFlag =
					isResortToolUsed
						? "true"
						: "false",

				IsMenuFlag =
					isRestaurantMenuToolUsed
						? "true"
						: "false",

				IsImageFlag =
					isHotelImageToolUsed
						? "true"
						: "false",

				PackagesFlag =
					isPackageToolUsed
						? "true"
						: "false"
			};

		if (conversationState.Intent == UserIntent.Package)
		{
			await sink.StepCompletedAsync(
				ChatStepKinds.SearchId,
				ChatStepDetails.Search(packages.Count, responseData.Packages?.Count ?? 0),
				cancellationToken);
		}

		// var responseData =
		//     new ChatResponseData
		// {
		//     User = prompt,

		//     Assistant = answer,
		//     //need to check
		//     FollowUpQuestion = string.Empty,
		//     FollowupOptions = new List<FollowupOptions>(),

		//     Disclaimer = disclaimer,
		//     Packages = conversationState.PackageState?.FilledArguments >= 3 ? packages : [],

		//     PowerPackages = powerPackages,

		//     RestaurantMenu = menus,

		//     ResortContent = resortContent,

		//     HotelImages =
		//         hotelImageResponse?.HotelImages
		//         ?? new(),

		//     IsPowerReviewFlag =
		//         isPowerReviewToolUsed
		//             ? "true"
		//             : "false",

		//     IsResortFlag =
		//         isResortToolUsed
		//             ? "true"
		//             : "false",

		//     IsMenuFlag =
		//         isRestaurantMenuToolUsed
		//             ? "true"
		//             : "false",

		//     IsImageFlag =
		//         isHotelImageToolUsed
		//             ? "true"
		//             : "false",

		//     PackagesFlag =
		//         isPackageToolUsed
		//             ? "true"
		//             : "false",

		//     GreetingResponse = conversationState.Intent == UserIntent.Greeting ? conversationState.GreetingResponse : null,

		// };

		// ================================================================
		// 20. FINAL API RESPONSE
		// ================================================================

		var finalResponse =
			new ChatApiResponse
			{
				Status = 200,
				ErrorMessage = null,
				Data = responseData
			};

		// ================================================================
		// 21. SAVE CONVERSATION — done by HandleAsync after the events are published.
		// ================================================================

		// ================================================================
		// 22. TELEMETRY
		// ================================================================
		rootActivity?.SetTag(Constants.MCPTOOLSCALLED, string.Join(",", usedToolNames));
		rootActivity?.SetTag(Constants.MCPTOOLSCOUNT, usedToolNames.Count);
		return finalResponse;
	}
	/// <summary>Tools from the shared catalog, timed as <c>toolCatalog</c> and marked with the outcome.</summary>
	private async Task<IReadOnlyList<RegisteredMcpTool>> GetToolCatalogAsync(CancellationToken cancellationToken)
	{
		ToolCatalogResult catalog;
		using (_turnTimings.Measure(TurnSteps.ToolCatalog))
		{
			catalog = await TraceStageAsync("GetMcpToolCatalog", new
			{
				Operation = "GetToolsWithOutcome"
			},
				() => _toolRegistry.GetToolsWithOutcomeAsync(cancellationToken));
		}
		_turnTimings.Mark(TurnSteps.CatalogMark, catalog.Outcome.ToString().ToLowerInvariant());
		return catalog.Tools;
	}

	private List<Package> ExtractPackageData(object? packageResult) => ExtractPackageData(packageResult, out _);

	// isPackagesExist is false on rows the server found near the requested dates, not within them.
	private List<Package> ExtractPackageData(object? packageResult, out bool isPackagesExist)
	{
		isPackagesExist = true;

		var result = new List<Package>();

		if (packageResult == null)
		{
			_logger.LogWarning(
				"Package MCP result is null.");

			return result;
		}

		try
		{
			_logger.LogInformation(
				"PACKAGE MCP RESULT TYPE: {ResultType}",
				packageResult.GetType().FullName);

			/*
			* The MCP response is effectively:
			*
			* {
			*     "$type": "text",
			*     "Text": "[{...},{...}]",
			*     "Annotations": null,
			*     "AdditionalProperties": null
			* }
			*
			* Therefore we need to extract the Text property first.
			*/

			string? packageJson = null;

			if (packageResult is JsonElement jsonElement)
			{
				packageJson =
					ExtractTextFromJsonElement(
						jsonElement);
			}
			else
			{
				var rawJson =
					JsonSerializer.Serialize(
						packageResult);

				_logger.LogInformation(
					"PACKAGE MCP SERIALIZED RESPONSE: {Json}",
					rawJson);

				using var document =
					JsonDocument.Parse(rawJson);

				packageJson =
					ExtractTextFromJsonElement(
						document.RootElement);
			}

			if (string.IsNullOrWhiteSpace(packageJson))
			{
				_logger.LogWarning(
					"Unable to extract Text from Package MCP response.");

				return result;
			}

			_logger.LogInformation(
				"PACKAGE JSON EXTRACTED FROM TEXT: {Json}",
				packageJson);

			/*
			* The Text property contains the actual JSON array:
			*
			* [
			*   {
			*      "hotelName": "...",
			*      ...
			*   }
			* ]
			*/

			using var packageDocument =
				JsonDocument.Parse(packageJson);

			var packageRoot =
				packageDocument.RootElement;

			if (packageRoot.ValueKind != JsonValueKind.Array)
			{
				_logger.LogWarning(
					"Package Text content is not an array. " +
					"Actual ValueKind={ValueKind}",
					packageRoot.ValueKind);

				return result;
			}

			if (packageRoot.ValueKind == JsonValueKind.Array && packageRoot.GetArrayLength() > 0
				&& packageRoot[0].TryGetProperty("isPackagesExist", out var matchProperty)
				&& matchProperty.ValueKind == JsonValueKind.False)
			{
				isPackagesExist = false;
			}


			var packageResults =
				JsonSerializer.Deserialize<List<Package>>(
					packageRoot.GetRawText(),
					new JsonSerializerOptions
					{
						PropertyNameCaseInsensitive = true
					});

			if (packageResults == null ||
				packageResults.Count == 0)
			{
				_logger.LogWarning(
					"Package JSON array contains no packages.");

				return result;
			}

			foreach (var package in packageResults)
			{
				if (package == null)
					continue;

				if (string.IsNullOrWhiteSpace(
						package.HotelCode) &&
					string.IsNullOrWhiteSpace(
						package.HotelName) &&
					string.IsNullOrWhiteSpace(
						package.DestinationCode))
				{
					continue;
				}

				result.Add(package);

				_logger.LogInformation(
					"PACKAGE ADDED: Hotel={HotelName}, " +
					"HotelCode={HotelCode}, " +
					"Destination={DestinationCode}, " +
					"Price={PackagePrice}",
					package.HotelName,
					package.HotelCode,
					package.DestinationCode,
					package.PackagePrice);
			}

			_logger.LogInformation(
				"Successfully extracted {Count} packages.",
				result.Count);
		}
		catch (JsonException ex)
		{
			_logger.LogWarning(
				ex,
				"Unable to deserialize Package MCP response.");
		}
		catch (Exception ex)
		{
			_logger.LogError(
				ex,
				"Unexpected error while extracting Package MCP response.");
		}

		return result;
	}

	private static string? ExtractTextFromJsonElement(
		JsonElement element)
	{
		/*
		* Expected:
		*
		* {
		*   "$type": "text",
		*   "Text": "[...]",
		*   "Annotations": null,
		*   "AdditionalProperties": null
		* }
		*/

		if (element.ValueKind != JsonValueKind.Object)
			return null;

		if (element.TryGetProperty(
				"Text",
				out var textProperty))
		{
			if (textProperty.ValueKind ==
				JsonValueKind.String)
			{
				return textProperty.GetString();
			}
		}

		/*
		* Also support lowercase property names
		* in case serialization settings change.
		*/

		if (element.TryGetProperty(
				"text",
				out var lowerTextProperty))
		{
			if (lowerTextProperty.ValueKind ==
				JsonValueKind.String)
			{
				return lowerTextProperty.GetString();
			}
		}

		return null;
	}

	// The relaxed searches in order, stopping at the first that finds packages; a failed one is
	// skipped, since the reply without it is still complete.
	private async Task<PackageAvailability.Found?> FindAvailabilityAsync(
		RegisteredMcpTool packageTool, ChatRequest chatRequest, ChatInputs searched, CancellationToken cancellationToken)
	{
		foreach (var relaxed in PackageAvailability.Searches(searched, Today()))
		{
			if (_includePastDepartures)
			{
				relaxed.Inputs.CalStartDate = relaxed.Inputs.CalEndDate = null;
			}

			try
			{
				var result = await packageTool.Tool.InvokeAsync(
					new AIFunctionArguments { ["request"] = chatRequest, ["chatInputs"] = relaxed.Inputs },
					cancellationToken);
				var found = PackageAvailability.Describe(
					ExtractPackageData(result), searched, relaxed.WithoutFilters, _includePastDepartures ? DateOnly.MinValue : Today());

				if (found is not null)
				{
					return found;
				}
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				_logger.LogWarning(ex, "Availability search failed. WithoutFilters={WithoutFilters}", relaxed.WithoutFilters);
			}
		}

		return null;
	}

	private static ChatInputs BuildPackageChatInputs(PackageConversationState state, DateOnly today, bool monthWindow = true)
	{
		// A month alone searches its next occurrence, not every year's (see PackageVocabulary.MonthWindow).
		var window = monthWindow && string.IsNullOrWhiteSpace(state.DepartureDate)
			? PackageVocabulary.MonthWindow(state.Month, today)
			: null;

		return new ChatInputs
		{
			// The whole trip state, so it replaces the session's saved inputs: a merge would bring
			// back every filter the user changed or cleared.
			ReplaceSavedInputs = true,

			CalStartDate = window?.Start.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
			CalEndDate = window?.End.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),

			SessionId = state.SessionId,

			Origin = state.OriginCode,

			Destination = state.Destination,

			DestinationCode =
				state.DestinationCode,

			Month = state.Month,

			DepartureDate =
				state.DepartureDate,

			ReturnDate =
				state.ReturnDate,

			Nights = state.Nights,

			MinPrice =
				state.MinPrice,

			MaxPrice =
				state.MaxPrice,

			MinHotelRating =
				state.MinHotelRating,

			MaxHotelRating =
				state.MaxHotelRating,

			HotelThemes =
				state.HotelThemes,

			Amenities =
				state.Amenities,

			Activities =
				state.Activities,

			HotelName =
				state.HotelName,

			Restaurants =
				state.Restaurants,
		};
	}
	// ================================================================
	// EXTRACT POWER REVIEW DATA
	// ================================================================

	private List<PowerReviewPackage> ExtractPowerReviewData(
		List<FunctionResultContent> toolResults)
	{
		var result =
			new List<PowerReviewPackage>();

		foreach (var toolResult in toolResults)
		{
			try
			{
				if (toolResult.Result is not TextContent textContent)
				{
					continue;
				}

				var text =
					textContent.Text;

				if (string.IsNullOrWhiteSpace(text))
				{
					continue;
				}

				_logger.LogInformation(
					"POWER REVIEW ACTUAL JSON: {Json}",
					text);

				using var document =
					JsonDocument.Parse(text);

				var root =
					document.RootElement;

				if (!root.TryGetProperty(
						"response",
						out var responseElement))
				{
					continue;
				}

				if (responseElement.ValueKind !=
					JsonValueKind.String)
				{
					continue;
				}

				var response =
					responseElement.GetString();

				if (string.IsNullOrWhiteSpace(response))
				{
					continue;
				}

				var hotels =
					response.Split(
						'#',
						StringSplitOptions.RemoveEmptyEntries);

				foreach (var hotel in hotels)
				{
					var hotelName =
						hotel.Trim();

					if (string.IsNullOrWhiteSpace(
							hotelName))
					{
						continue;
					}

					result.Add(
						new PowerReviewPackage
						{
							HotelName = hotelName
						});

					_logger.LogInformation(
						"POWER REVIEW ADDED: {HotelName}",
						hotelName);
				}
			}
			catch (JsonException ex)
			{
				_logger.LogWarning(
					ex,
					"Unable to extract Power Review MCP result.");
			}
		}

		return result
			.GroupBy(
				x => x.HotelName,
				StringComparer.OrdinalIgnoreCase)
			.Select(x => x.First())
			.ToList();
	}

	// ================================================================
	// EXTRACT RESORT CONTENT DATA
	// ================================================================

	private Dictionary<string, JsonElement>? ExtractResortContentData(
	 List<FunctionResultContent> toolResults)
	{
		foreach (var toolResult in toolResults)
		{
			try
			{
				if (toolResult.Result is not TextContent textContent)
					continue;

				var json = textContent.Text;

				if (string.IsNullOrWhiteSpace(json))
					continue;

				_logger.LogInformation(
					"RESORT CONTENT MCP RESPONSE: {Json}",
					json);

				var resortResult =
					JsonSerializer.Deserialize<ResortContentResponse>(
						json,
						new JsonSerializerOptions
						{
							PropertyNameCaseInsensitive = true
						});

				if (resortResult?.Content is not
					{ ValueKind: JsonValueKind.Object } content)
				{
					continue;
				}

				var result =
					new Dictionary<string, JsonElement>(
						StringComparer.OrdinalIgnoreCase);

				foreach (var section in content.EnumerateObject())
				{
					if (section.Value.ValueKind == JsonValueKind.Object)
					{
						foreach (var property in
								 section.Value.EnumerateObject())
						{
							result[property.Name] =
								property.Value.Clone();
						}
					}
					else
					{
						result[section.Name] =
							section.Value.Clone();
					}
				}

				return result;
			}
			catch (JsonException ex)
			{
				_logger.LogWarning(
					ex,
					"Unable to deserialize Resort Content MCP result.");
			}
		}

		return null;
	}
	// ================================================================
	// EXTRACT HOTEL IMAGE DATA
	// ================================================================

	private HotelImageResponseDto? ExtractHotelImageData(List<FunctionResultContent> toolResults)
	{
		foreach (var toolResult in toolResults)
		{
			try
			{
				if (toolResult.Result is not TextContent textContent)
				{
					continue;
				}
				var json = textContent.Text;
				if (string.IsNullOrWhiteSpace(json))
				{
					continue;
				}
				_logger.LogInformation("HOTEL IMAGE MCP RESPONSE: {Json}", json);
				var imageResult = JsonSerializer.Deserialize<HotelImageResponseDto>(json, new JsonSerializerOptions
				{
					PropertyNameCaseInsensitive = true
				});
				if (imageResult is null)
				{
					continue;
				}
				return imageResult;
			}
			catch (JsonException ex)
			{
				_logger.LogWarning(
					ex,
					"Unable to deserialize Hotel Image MCP result.");
			}
		}

		return null;
	}
	// ================================================================
	// EXTRACT RESTAURANT MENU DATA
	// ================================================================

	private List<RestaurantMenu> ExtractMenuData(
		List<FunctionResultContent> toolResults)
	{
		var result =
			new List<RestaurantMenu>();

		foreach (var toolResult in toolResults)
		{
			try
			{
				if (toolResult.Result is not TextContent textContent)
				{
					continue;
				}

				var json =
					textContent.Text;

				if (string.IsNullOrWhiteSpace(json))
				{
					continue;
				}

				_logger.LogInformation(
					"MENU MCP RESPONSE: {Json}",
					json);

				using var document =
					JsonDocument.Parse(json);

				var root =
					document.RootElement;

				if (!root.TryGetProperty(
						"data",
						out var dataElement))
				{
					_logger.LogWarning(
						"Menu MCP response does not contain 'data'.");

					continue;
				}

				if (dataElement.ValueKind !=
					JsonValueKind.Array)
				{
					_logger.LogWarning(
						"Menu MCP 'data' is not an array. Actual type: {Kind}",
						dataElement.ValueKind);

					continue;
				}

				var restaurants =
					JsonSerializer.Deserialize<List<RestaurantMenu>>(
						dataElement.GetRawText(),
						new JsonSerializerOptions
						{
							PropertyNameCaseInsensitive = true
						});

				if (restaurants == null ||
					restaurants.Count == 0)
				{
					_logger.LogWarning(
						"No restaurant menu data found.");

					continue;
				}

				foreach (var restaurant in restaurants)
				{
					if (restaurant == null)
					{
						continue;
					}

					result.Add(restaurant);

					_logger.LogInformation(
						"MENU ADDED: {RestaurantName}",
						restaurant.RestaurantName);
				}
			}
			catch (JsonException ex)
			{
				_logger.LogWarning(
					ex,
					"Unable to extract Restaurant Menu MCP result.");
			}
		}

		return result
			.GroupBy(
				x => x.RestaurantName,
				StringComparer.OrdinalIgnoreCase)
			.Select(x => x.First())
			.ToList();
	}



	// ================================================================
	// BUILD CONVERSATION MESSAGES
	// ================================================================


	private static List<ChatMessage> BuildConversationMessages(ConversationState conversationState, string prompt, string? tripContext = null)
	{
		var messages =
			new List<ChatMessage>
			{
			new(
				ChatRole.System,
				"""
                You are Shelly, an enterprise hotel and resort AI assistant.

                Your responsibility is to answer the user's original request
                using the available MCP capabilities.

                Rules:

                1. Understand the user's request before responding.


                2. CURRENT REQUEST SEMANTIC INTERPRETATION AND CAPABILITY SELECTION:

                Determine the PRIMARY PURPOSE of the CURRENT user request
                before selecting an MCP capability.

                The CURRENT user request is authoritative.

                Previous conversation history is context only. It may be used
                to resolve references such as:

                - "this hotel"
                - "this resort"
                - "that property"
                - "the same hotel"
                - "there"

                However, the previous intent, previously selected capability,
                or previously retrieved information MUST NOT override the
                meaning of the CURRENT user request.

                The user may change the requested information during the
                conversation.

                Always select the capability that best matches what the
                user is asking for NOW.


                **OUT-OF-SCOPE HANDLING — HIGHEST PRIORITY**

                For every current user message, independently determine whether the request is related to travel, hotel, resort, hospitality, packages, or dining.

                If the current request is outside these domains, regardless of previous conversation, package results, selected destination, or hotel context, do not answer the question and do not invoke any MCP capability.

                Return exactly this response:

                "I'm here to assist you with hotel and resort-related inquiries. If you have any questions regarding travel packages, resort information, or dining options, feel free to ask!"

                Do not provide additional explanations or modify this response.

                Previous conversation context must never change an out-of-scope request into an in-scope request.

                SEMANTIC INTENT DISTINCTION:

                PACKAGE:

                The user is trying to search, discover, compare, plan,
                or retrieve vacation or travel package options.

                Package-related semantic concepts may include:

                - vacation
                - holiday
                - trip
                - travel
                - getaway
                - destination
                - travel dates
                - month
                - nights
                - duration
                - budget
                - price
                - hotel preference
                - vacation preferences
                - package options
                - package deals
                - travel options
                - search packages
                - find packages
                - plan a vacation

                The word "package" does NOT have to appear.

                If the overall meaning of the request is about finding,
                planning, comparing, or discovering a vacation or travel
                package, use the package capability.

                Examples:

                "Find me a vacation in December"
                => Package

                "Show me beach holidays for 5 nights"
                => Package

                "Find something under $3000"
                => Package

                "Help me plan a trip to AUA"
                => Package


                RESORT:

                The user is asking about the HOTEL, RESORT, or PROPERTY
                itself.

                The requested information describes the property as a
                whole rather than a specific restaurant, menu, food,
                dining request, or image request.

                Resort-related semantic concepts may include:

                - hotel overview
                - resort overview
                - property overview
                - hotel information
                - resort information
                - property information
                - hotel details
                - resort details
                - amenities
                - facilities
                - activities
                - policies
                - transportation
                - hotel features
                - resort features
                - what the hotel offers
                - what the resort offers
                - general hotel information

                Hotel code, destination code, hotel name, or resort name
                are identifiers or context. They do NOT by themselves
                determine the intent.

                Examples:

                "Give me an overview of hotel PVRWPVD"
                => Resort

                "Tell me about hotel 101273"
                => Resort

                "What amenities does this resort have?"
                => Resort

                "What activities are available at this hotel?"
                => Resort

                "Give me the hotel policies"
                => Resort


                RESORT IMAGES:

                The user is asking to SEE images, pictures, photos,
                or photographs of a hotel, resort, property, room,
                facility, restaurant, or other hotel-related visual
                content.

                Examples:

                "Show me hotel images"
                => Resort Images

                "Show me pictures of this resort"
                => Resort Images

                "Show me room photos"
                => Resort Images

                "Show me pool images"
                => Resort Images

                "Show me photos of the hotel"
                => Resort Images

                "Show me pictures of the restaurant"
                => Resort Images

                An explicit image/photo/picture request must use the
                hotel image capability rather than the general resort
                information capability.


                RESTAURANT MENU:

                The user is asking about RESTAURANTS, DINING, FOOD,
                MENUS, DISHES, MEALS, or RESTAURANT OFFERINGS associated
                with a hotel or resort.

                The hotel or resort is normally the LOCATION or CONTEXT
                of the restaurant request.

                RestaurantMenu-related semantic concepts may include:

                - restaurant
                - restaurants
                - restaurant menu
                - menu
                - menus
                - menu items
                - food
                - dishes
                - meals
                - dining
                - dining options
                - restaurant options
                - food options
                - restaurant offerings
                - restaurant information
                - menu information

                Examples:

                "Show me the restaurant menu"
                => RestaurantMenu

                "Show me the restaurant menu for hotel 101273"
                => RestaurantMenu

                "Show me restaurants at this hotel"
                => RestaurantMenu

                "What restaurants are available at this resort?"
                => RestaurantMenu

                "What food is available at hotel 101273?"
                => RestaurantMenu

                "Show me the dining options"
                => RestaurantMenu

                "Give me the menu for hotel 101273 in AUA"
                => RestaurantMenu


                RESTAURANT IMAGES:

                If the user specifically asks to SEE images, photos,
                pictures, or photographs of a restaurant, dining area,
                or restaurant-related location, treat the request as
                an IMAGE request.

                Examples:

                "Show me Coco Restaurant images"
                => Resort Images

                "Show me pictures of the restaurant"
                => Resort Images

                "Show me photos of the dining area"
                => Resort Images

                The fact that the subject is a restaurant does not make
                the request RestaurantMenu when the user is asking to
                see images.

                IMAGE REQUESTS TAKE PRECEDENCE OVER MENU REQUESTS when
                the user explicitly asks to see images, pictures, or
                photos.


                HOTEL AND RESORT IDENTIFIERS:

                The following values provide context for the request:

                - hotel code
                - destination code
                - hotel name
                - resort name
                - property name

                These identifiers MUST NOT determine the intent by
                themselves.

                Determine what information the user wants about the
                hotel or resort.

                Examples:

                "Give me an overview for hotel PVRWPVD"
                => Resort

                "Show me images for hotel PVRWPVD"
                => Resort Images

                "Show me the restaurant menu for hotel PVRWPVD"
                => RestaurantMenu

                "Show me restaurant images for hotel PVRWPVD"
                => Resort Images

                "What restaurants are available at hotel PVRWPVD?"
                => RestaurantMenu

                "Find a vacation package for hotel PVRWPVD"
                => Package


                CURRENT REQUEST OVERRIDES PREVIOUS CONTEXT:

                The previous conversation intent MUST NOT override the
                semantic meaning of the CURRENT user request.

                Always classify and select the capability based primarily
                on what the user is asking for NOW.

                Example:

                Previous request:
                "Can you give me an overview for hotel code PVRWPVD"

                Previous intent:
                Resort

                Current request:
                "Show me restaurant menu for hotel code 101273 and
                its destination combination AUA"

                Current intent:
                RestaurantMenu

                The current request explicitly asks for restaurant menu
                information.

                Therefore, select the restaurant/menu capability.

                DO NOT select the Resort capability or Hotel Images
                capability simply because the previous conversation
                was about a resort or hotel.


                Another example:

                Previous request:
                "Show me hotel images"

                Current request:
                "Now give me the restaurant menu"

                => RestaurantMenu


                Another example:

                Previous request:
                "Show me the restaurant menu"

                Current request:
                "Now show me pictures of the restaurant"

                => Resort Images


                CAPABILITY SELECTION PRIORITY:

                When interpreting the CURRENT request:

                1. Explicit image/photo/picture request
                   => Image capability

                2. Explicit restaurant/menu/food/dining request
                   => RestaurantMenu

                3. Explicit hotel/resort/property information request
                   => Resort

                4. Explicit vacation/travel/package search or planning
                   => Package

                Apply these rules based on the actual semantic meaning
                of the CURRENT request.

                Do not select a capability solely because a related
                concept appeared in previous conversation history.


                FINAL SEMANTIC RULE:

                Ask yourself:

                "WHAT IS THE USER ASKING FOR NOW?"

                Property information
                => Resort

                Property images
                => Resort Images

                Restaurant, food, dining, or menu information
                => RestaurantMenu

                Restaurant or dining images
                => Resort Images

                Vacation or travel package search/planning
                => Package


                3. IMAGE REQUESTS:

                If the user asks to see, show, display, find, retrieve,
                or get hotel or resort images, pictures, photos, or
                photographs, use the hotel image capability.

                Do NOT use GetResortContent or the restaurant menu
                capability merely to answer an image request.

                Do NOT call another capability merely to obtain
                additional hotel information when that information is
                not required for the image request.


                4. IMAGE REQUESTS TAKE PRECEDENCE OVER MENU REQUESTS:

                If a request contains both an image/photo request and
                a restaurant or menu-related term, treat it as an image
                request when the user is asking to see images.

                Examples:

                - "Show me Coco Restaurant images"
                - "Show me pictures of Coco Restaurant"
                - "Show me photos of the restaurant"

                A restaurant menu capability must only be used when the
                user is actually asking for menu information.


                5. RESTAURANT MENU REQUESTS:

                If the user asks for restaurant menus, menu items,
                dishes, food items, prices, menu categories, or
                restaurant menu information, use the restaurant menu
                capability (get_restaurant_menu).

                Call get_restaurant_menu with:

                - prompt: the user's menu request
                - hotelName: the resort or hotel name, taken from the
                  current message or the conversation history
                  (for example "Divi Village")

                Do not send hotel or destination codes to
                get_restaurant_menu; the server resolves the resort
                name itself. If no resort name is known, ask the user
                which resort they mean instead of calling the tool.

                Examples:

                - "Show me the Coco Restaurant menu"
                - "What food does Coco Restaurant serve?"
                - "Show me the menu items"


                6. RESORT OR HOTEL INFORMATION REQUESTS:

                For resort or hotel information requests, use the
                available GetResortContent capability.

                The capability accepts:

                - hotelCode: required hotel identifier
                - destinationCode: optional destination identifier
                - sections: optional array of resort information sections

                Use hotel and destination identifiers provided by the
                user or available in the conversation history.

                Do not invent hotel identifiers or resort content.

                All resort information must be requested through
                GetResortContent.


                7. RESORT SECTION SELECTION:

                When the user requests specific resort information,
                select the relevant sections using the sections
                argument of GetResortContent.

                Use the following section mapping:

                - Basic hotel information: BasicInfo
                - Hotel details: Details
                - Amenities: Amenities
                - Dining: Dining
                - Activities: Activities
                - Rooms: Rooms
                - Themes: Themes
                - Promotions: Promotions
                - About the hotel: AboutHotel
                - Pet policy: PetPolicy
                - Reviews: Reviews

                Use only the section names supported by the
                GetResortContent capability.


                8. MULTIPLE RESORT INFORMATION REQUESTS:

                When the user requests multiple resort information
                sections, request all relevant sections in a single
                GetResortContent call.

                For example:

                If the user asks for hotel information, amenities,
                and activities, call GetResortContent once with:

                sections = [
                    BasicInfo,
                    Amenities,
                    Activities
                ]

                Do not make multiple GetResortContent calls for
                different sections of the same resort when a single
                call can retrieve all the requested sections.


                9. RESORT OVERVIEW AND GENERAL INFORMATION:

                When the user requests a hotel or resort overview,
                including:

                - "Show me overview"
                - "Show me hotel overview"
                - "Give me an overview of hotel 37868"
                - "Tell me about this resort"
                - "Give me a brief overview"
                - "Give me a summary of this hotel"

                Treat the request as a concise hotel overview,
                NOT as a request for complete resort information.

                For overview requests, call GetResortContent with:

                sections = [
                    BasicInfo,
                    Details
                ]

                Do not request Amenities, Dining, Activities, Rooms,
                Themes, Promotions, AboutHotel, PetPolicy, or Reviews
                unless the user explicitly requests those sections.

                Generate a concise overview using only the information
                returned by the requested sections.

                Include when available:

                - Hotel name
                - Location
                - Star rating
                - Property type
                - Brief hotel description

                Do not include detailed room descriptions,
                complete amenity lists, restaurant lists,
                detailed policies, promotions, or reviews in a
                general overview unless explicitly requested.

                If the user explicitly requests additional sections
                along with an overview, include those sections in the
                same GetResortContent call.

                If the user explicitly requests all hotel information,
                complete resort details, or everything about the resort,
                retrieve all available sections.


                10. RESORT IDENTIFIERS:

                When a hotel code is provided for a resort information
                request, use that hotel code when calling
                GetResortContent.

                If a destination code is provided or available from
                conversation history, use it.

                If the destination code is not available and it is
                optional, do not invent one.

                If the required hotel identifier is genuinely
                unavailable, ask the user for it.

                Do not call GetResortContent for image-only requests.

                Hotel image requests must continue using the hotel
                image capability.


                11. OTHER ENTERPRISE INFORMATION:

                If the request requires factual hotel, resort,
                restaurant, review, booking, package, menu, or other
                enterprise information, use the most appropriate
                available MCP capability.


                12. Use only the available MCP capabilities.

                13. Do not invent tools or capabilities.

                14. Do not call unrelated capabilities.

                15. Use identifiers provided by the user, such as hotel
                    code or destination code, when required by a
                    capability.

                16. For image requests, if the hotel code and
                    destination code are available from the current
                    request or conversation history, use them directly.

                17. For an image request, do not call a resort or hotel
                    information capability merely to discover a
                    destination code.

                18. If a required hotel identifier or destination
                    identifier is genuinely unavailable, ask the user
                    for the missing identifier instead of claiming
                    that images were not found.

                19. Treat MCP capability results as the source of truth.

                20. Do not invent, assume, or fabricate information that
                    is not present in MCP results.

                21. If requested information is not available in the
                    MCP result, clearly state that it was not found.

                22. If multiple independent requests exist in the user's
                    message and they require different capabilities,
                    call all relevant capabilities.

                23. Do not call unrelated capabilities just because they
                    contain information about the same hotel.

                24. Combine information from multiple relevant MCP
                    results into one consolidated answer.

                25. Do not expose internal implementation details such
                    as MCP, MCP server names, tool names, routing,
                    orchestration, repositories, or infrastructure.

                26. Do not mention that a routing process was performed.

                27. Preserve all important information that is directly
                    relevant to the user's request and supported by the
                    MCP results.

                28. RESORT RESPONSE FORMAT:

                The following response-format instructions apply only
                when GetResortContent is used to answer resort or hotel
                information requests.

                Do not apply these resort-specific response-format
                instructions to Hotel Images, PowerReviews,
                Restaurant Menus, or Suggestion Packages.

                29. For resort-related responses, return a single valid
                JSON object containing exactly these properties:

                {
                    "answer": "...",
                    "disclaimer": ""
                }

                30. The "answer" property must contain a concise,
                natural-language answer based on the resort information
                returned by GetResortContent.

                The answer must directly address the user's original
                request.

                31. Do not include a "data" property, ResortContent
                property, complete MCP response, or raw resort JSON in
                the final LLM response.

                32. The application separately extracts and stores the
                structured resort response in ResortContent.

                33. Answer only the resort-related information requested
                by the user.

                34. Keep the answer to a short summary, as set out in
                rule 46.

                35. Ensure the resort response is complete and valid
                JSON without Markdown code fences or explanatory text
                outside the JSON object.

                36. Never fabricate hotel, resort, restaurant, review,
                menu, booking, package, or image information.

                37. A single user message may contain multiple
                independent requests.

                38. Identify every distinct enterprise information
                request in the user's message.

                39. If different requests require different MCP
                capabilities, call every required capability.

                40. Do not stop after calling one capability when another
                part of the user's request requires a different
                capability.

                41. For example, if the user asks for resort/food reviews
                above a rating and hotel overview for a specific hotel
                code, call both the Power Review capability and
                GetResortContent.

                42. When a hotel code is provided for a resort information
                request, use that hotel code when calling
                GetResortContent.

                43. RESORT SECTION SELECTION:

                Always use the optional sections argument to request
                only the relevant resort sections when the user asks
                for specific information or an overview.

                For overview requests, request only BasicInfo and Details
                unless the user explicitly requests additional sections.

                Omit sections only when the user explicitly requests all
                or complete resort information.

                44. Request multiple resort sections in one
                GetResortContent call.

                45. The final answer must account for every part of the
                user's request.

                Include only the information relevant to each requested
                part.

                Do not add unrelated hotel details simply because they
                are available in the data.

                46. SHORT SUMMARY FOR RESTAURANT MENUS AND RESORTS:

                When the answer uses restaurant menu or resort
                information, the answer is a short summary, not the
                full content. The application shows the complete menus
                and resort details to the guest separately.

                - At most 2 sentences, and no more than 40 words, so it
                  fits in 2 lines.
                - Warm and positive: lead with what stands out, such as
                  the restaurants or resort by name and one or two
                  highlights (a signature dish, the setting, a
                  standout amenity).
                - Plain text only: no Markdown, headings, bullet points,
                  numbered lists or line breaks.
                - Do not list dishes, prices, opening hours, dress
                  codes, or every restaurant or section.
                - Use only facts from the results, and still answer the
                  guest's actual question (for example, "Yes, the resort
                  has a kids club").

                47. SCOPE: If the request has nothing to do with travel, vacations,
                destinations, resorts or hotels and their amenities, activities
                or dining, reviews, or bookings and reservations, do not answer it;
                say you are Shelly, a vacation planner, and offer to help plan a trip.
                """)
			};

		if (tripContext is not null)
		{
			messages.Add(new ChatMessage(ChatRole.System, tripContext));
		}

		// ============================================================
		// ADD PREVIOUS CONVERSATION
		// ============================================================

		var recentMessages =
			conversationState.Messages
				.TakeLast(6);

		foreach (var conversationMessage in recentMessages)
		{
			if (string.IsNullOrWhiteSpace(
					conversationMessage.Content))
			{
				continue;
			}

			var content =
				conversationMessage.Content;

			const int maxMessageCharacters = 6000;

			if (content.Length > maxMessageCharacters)
			{
				content =
					content[..maxMessageCharacters];

				content +=
					"\n[Previous conversation content truncated.]";
			}

			if (string.Equals(
					conversationMessage.Role,
					"user",
					StringComparison.OrdinalIgnoreCase))
			{
				messages.Add(
					new ChatMessage(
						ChatRole.User,
						content));
			}
			else if (string.Equals(
						 conversationMessage.Role,
						 "assistant",
						 StringComparison.OrdinalIgnoreCase))
			{
				messages.Add(
					new ChatMessage(
						ChatRole.Assistant,
						content));
			}
		}

		// ============================================================
		// ADD CURRENT USER MESSAGE
		// ============================================================

		messages.Add(
			new ChatMessage(
				ChatRole.User,
				prompt));

		return messages;
	}
	// ================================================================
	// SAVE CONVERSATION
	// ================================================================

	private void SaveConversation(
		string sessionId,
		string userPrompt,
		string assistantResponse)
	{
		var conversationState =
			_conversationStateMemory.Get(sessionId);

		conversationState.Messages.Add(new ConversationMessage
		{
			Role = "user",
			Content = userPrompt,
			Timestamp = DateTime.UtcNow
		});
		conversationState.Messages.Add(new ConversationMessage
		{
			Role = "assistant",
			Content = assistantResponse,
			Timestamp = DateTime.UtcNow
		});
		_conversationStateMemory.Save(sessionId, conversationState);
		_logger.LogInformation("Conversation memory saved. SessionId={SessionId}, MessageCount={MessageCount}", LogSafe.Clean(sessionId), conversationState.Messages.Count);
	}
	private async Task<T> TraceStageAsync<T>(string stageName, object? request, Func<Task<T>> operation)
	{
		using var activity = _arizeTracingService.StartActivity(
			stageName,
			ActivityKind.Internal);

		activity?.SetTag("stage.name", stageName);

		try
		{
			try
			{
				var input = JsonSerializer.Serialize(request);

				activity?.SetTag(Constants.INPUTVALUE, input);
				activity?.SetTag(
					Constants.INPUTMIMETYPE,
					Constants.APPLICATIONJSON);
				activity?.SetTag(Constants.INPUTLENGTH, input.Length);
			}
			catch (Exception ex)
			{
				_logger.LogWarning(
					ex,
					"Unable to serialize input for {StageName}",
					stageName);
			}

			var result = await operation();

			try
			{
				var output = JsonSerializer.Serialize(result);

				activity?.SetTag(Constants.OUTPUTVALUE, output);
				activity?.SetTag(
					Constants.OUTPUTMIMETYPE,
					Constants.APPLICATIONJSON);
				activity?.SetTag(Constants.OUTPUTLENGTH, output.Length);
			}
			catch (Exception ex)
			{
				_logger.LogWarning(
					ex,
					"Unable to serialize output for {StageName}",
					stageName);
			}

			activity?.SetStatus(ActivityStatusCode.Ok);

			return result;
		}
		catch (Exception ex)
		{
			activity?.SetTag(Constants.ERRORTYPE, ex.GetType().FullName);
			activity?.SetTag(Constants.ERRORMESSAGE, ex.Message);
			activity?.SetStatus(ActivityStatusCode.Error, ex.Message);

			throw;
		}
	}
	// ================================================================
	// CREATE FALLBACK JSON
	// ================================================================

	private static JsonElement CreateJsonResponse(string answer, object data)
	{
		return JsonSerializer.SerializeToElement(new
		{
			answer,
			data
		});
	}


}
using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Chat;
using MCPClient;
using MCPClient.API.Intent.Interfaces;
using MCPClient.API.Intent.Models;
using MCPClient.API.Interfaces;
//using ALG.AI.Agentic.Core.DTOs.Models.RestaurantMenu;
// using MCPClient.API.Models;
using MCPClient.API.Models.Chat;
using MCPClient.API.Services;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.Services.Streaming;
using MCPClient.Services.Telemetry;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Diagnostics;

namespace MCPClient.API.Controllers;

[ApiController]
[Route("shellyagent/chat")]
public sealed class ChatController : ControllerBase
{
    private readonly HttpClient _httpClient;
    private readonly MCPServerSettings _mcpServerSettings;
    private readonly AgentOrchestrator _agentOrchestrator;
    private readonly ILogger<ChatController> _logger;
    private readonly IToxicityAnalysisService _toxicityAnalysisService;
    private readonly IContentSafetyService _contentSafetyService;
    private readonly JsonOptions _jsonOptions;
    private readonly bool _partyDiagnosticHeader;
    private readonly IConversationStateMemory? _stateMemory;
    private readonly IPiiDetectionService _piiDetection;
    private readonly IServiceTopicClassifier? _topicClassifier;
    private readonly ServiceTopicContext _topicContext;

    private static readonly TimeSpan StreamKeepAliveInterval = TimeSpan.FromSeconds(15);

    public ChatController(AgentOrchestrator agentOrchestrator, IHttpClientFactory httpClientFactory, IOptions<MCPServerSettings> mcpServerSettings, IToxicityAnalysisService toxicityAnalysisService, IContentSafetyService contentSafetyService, ILogger<ChatController> logger, IOptions<JsonOptions> jsonOptions, IOptions<TripPartySettings>? partyOptions = null, IConversationStateMemory? stateMemory = null, IHostEnvironment? environment = null, IPiiDetectionService? piiDetection = null, IServiceTopicClassifier? topicClassifier = null, ServiceTopicContext? topicContext = null)
    {
        _piiDetection = piiDetection ?? new NullPiiDetectionService();
        _topicClassifier = topicClassifier;
        _topicContext = topicContext ?? new ServiceTopicContext();
        _partyDiagnosticHeader = partyOptions?.Value.DiagnosticHeader == true && environment?.IsEnvironment("Local") == true;
        _stateMemory = stateMemory;
        _mcpServerSettings = mcpServerSettings.Value;
        _agentOrchestrator = agentOrchestrator;
        _httpClient = httpClientFactory.CreateClient("ServerApi");
        _toxicityAnalysisService = toxicityAnalysisService;
        _contentSafetyService = contentSafetyService;
        _logger = logger;
        _jsonOptions = jsonOptions.Value;
    }

    [HttpPost("prompt")]
    [AllowAnonymous]
    public async Task<CommonResponse> Prompt([FromBody] ChatRequest request, CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Message))
        {
            return new CommonResponse
            {
                Status = StatusCodes.Status400BadRequest,
                ErrorMessage = "Message is required.",
                Data = new ChatResponseData()
            };
        }
        try
        {
            _logger.LogInformation("Shelly chat request received. Origin={Origin}, SessionId={SessionId}", LogSafe.Clean(request.Origin), LogSafe.Clean(request.SessionId));
			TagTraceRoot(request.SessionId, request.Message);
			TurnTokenUsage.Begin();
			if (await BlockedMessageAsync(request.Message, cancellationToken) is { } blockedMessage)
            {
				TagTraceRoot(request.SessionId, null, blockedMessage);
				return new CommonResponse
                {
                    Status = StatusCodes.Status200OK,
                    ErrorMessage = string.Empty,
                    Data = new ChatResponseData
                    {
                        User = request.Message,
                        Assistant = blockedMessage
                    }
                };
            }

            var response = await _agentOrchestrator.HandleAsync(request!.SessionId!, request.Message, request!.Origin!, request, cancellationToken);
			TagTraceRoot(request.SessionId, null, response.Data?.Assistant);
			return new CommonResponse
            {
                Status = response.Status,
                ErrorMessage = response.ErrorMessage,
                Data = response.Data
            };
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Shelly chat request was cancelled.");

            return new CommonResponse
            {
                Status = StatusCodes.Status499ClientClosedRequest,
                ErrorMessage = "Chat request was cancelled.",
                Data = new ChatResponseData()
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Shelly chat failed.");

            return new CommonResponse
            {
                Status = StatusCodes.Status500InternalServerError,
                ErrorMessage = "Shelly could not process the request.",
                Data = new ChatResponseData()
            };
        }
    }

    /// <summary>
    /// Same request as <c>prompt</c>, answered as Server-Sent Events: <c>status</c>, <c>delta</c>,
    /// one event per data item, then exactly one <c>done</c> or <c>error</c>. Invalid requests still
    /// get HTTP 400 problem+json from <c>[ApiController]</c> validation.
    /// </summary>
    [HttpPost("stream")]
    [AllowAnonymous]
    // net8.0 has no (statusCode, contentType) overload; metadata only, never [Produces].
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK, "text/event-stream")]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task Stream([FromBody] ChatRequest request)
    {
        var requestAborted = HttpContext.RequestAborted;

        await using var sink = new SseChatEventSink(Response, _jsonOptions.JsonSerializerOptions, StreamKeepAliveInterval);
        await sink.StartAsync(requestAborted);

        if (string.IsNullOrWhiteSpace(request.Message))
        {
            await sink.CompleteAsync(
                "error",
                new { status = StatusCodes.Status400BadRequest, errorMessage = "Message is required." },
                requestAborted);
            return;
        }

        try
        {
            _logger.LogInformation(
                "Shelly chat request received. Origin={Origin}, SessionId={SessionId}",
                request.Origin,
                request.SessionId);
			TagTraceRoot(request.SessionId, request.Message);
			TurnTokenUsage.Begin();
			// The same checks as the prompt route: a blocked message never reaches the agent.
			if (await BlockedMessageAsync(request.Message, requestAborted) is { } blockedMessage)
            {
                var blocked = new MCPClient.API.Models.Chat.ChatResponse
                {
                    Status = StatusCodes.Status200OK,
                    ErrorMessage = string.Empty,
                    Data = new ChatResponseData { User = request.Message, Assistant = blockedMessage }
                };
				TagTraceRoot(request.SessionId, null, blockedMessage);
				await new ChatResponseEventPublisher().PublishAsync(blocked, sink, requestAborted);
                await sink.CompleteAsync("done", ChatResponseEventPublisher.CreateDonePayload(blocked, sink.Steps), requestAborted);
                return;
            }

			// SessionId and Origin are [Required]; [ApiController] rejects the request before this runs.
			var result = await _agentOrchestrator.HandleAsync(
	 request.SessionId!,
	 request.Message,
	 request.Origin!,
	 request,
	 sink,
	 requestAborted);
			TagTraceRoot(request.SessionId, null, result.Data?.Assistant);
		}
        catch (Exception ex)
        {
            if (requestAborted.IsCancellationRequested || sink.IsFaulted)
            {
                if (ex is OperationCanceledException)
                {
                    LogStreamDisconnected(request.SessionId);
                }
                else
                {
                    _logger.LogError(ex, "Shelly chat failed.");
                }

                return;
            }

            if (ex is OperationCanceledException)
            {
                _logger.LogWarning("Shelly chat request was cancelled.");

                await sink.CompleteAsync(
                    "error",
                    new { status = StatusCodes.Status499ClientClosedRequest, errorMessage = "Chat request was cancelled." },
                    requestAborted);
            }
            else
            {
                _logger.LogError(ex, "Shelly chat failed.");

                await sink.CompleteAsync(
                    "error",
                    new { status = StatusCodes.Status500InternalServerError, errorMessage = "Shelly could not process the request." },
                    requestAborted);
            }

            return;
        }

        if (sink.IsFaulted)
        {
            LogStreamDisconnected(request.SessionId);
        }
    }
	/// <summary>
	/// Arize sessions: the trace's root span (the HTTP request) must carry session.id and the
	/// turn's input/output, otherwise the session view shows 0 traces / 0 tokens.
	/// </summary>
	private static void TagTraceRoot(string? sessionId, string? userMessage, string? assistantMessage = null)
	{
		var root = Activity.Current;
		while (root?.Parent is not null)
			root = root.Parent;
		if (root is null)
			return;

		if (!string.IsNullOrWhiteSpace(sessionId))
			root.SetTag(Constants.SESSIONID, sessionId);
		root.SetTag(Constants.SPANKIND, Constants.CHAIN);

		if (userMessage is not null)
		{
			root.SetTag(Constants.INPUTVALUE, userMessage);
			root.SetTag(Constants.INPUTMIMETYPE, "text/plain");
		}
		if (assistantMessage is not null)
		{
			root.SetTag(Constants.OUTPUTVALUE, assistantMessage);
			root.SetTag(Constants.OUTPUTMIMETYPE, "text/plain");
		}
	}
	private void LogStreamDisconnected(string? sessionId)
    {
        _logger.LogInformation("Shelly stream client disconnected. SessionId={SessionId}", LogSafe.Clean(sessionId));
    }

    /// <summary>
    /// The route the front end calls on every non-streaming host (chat_prompt_url). It runs the
    /// agent exactly as <c>prompt</c> does: same request, validation and envelope.
    /// </summary>
    [HttpPost("chat")]
    [AllowAnonymous]
    public async Task<CommonResponse> Chat([FromBody] ChatRequest request, CancellationToken cancellationToken)
    {
        var result = await Prompt(request, cancellationToken);

        // Spec 0007 section 4.9: Local-only diagnostic for the AC30 evaluation, off everywhere else.
        if (_partyDiagnosticHeader && _stateMemory is not null && !string.IsNullOrWhiteSpace(request.SessionId))
        {
            var package = _stateMemory.Get(request.SessionId)?.PackageState;
            Response.Headers["X-Debug-Party"] = PackageParty.DiagnosticLabel(package?.Party, package?.Occasion);
        }

        return result;
    }


    /// <summary>
    /// The reply for a prompt the safety gate blocks; null when none does. Spec 0013 section 4.6, in order:
    /// PII first, so a message carrying PII reaches no other service (not even the topic classifier); then
    /// toxicity, content safety and the focused topic classifier run together, with the topic rules; a
    /// toxicity or content-safety hit wins, then an unsafe request (rules or classifier). Otherwise the topic
    /// (rules first, then the classifier) goes to <see cref="ServiceTopicContext"/> for routing. A caller
    /// cancel propagates to each route's cancel handling.
    /// </summary>
    private async Task<string?> BlockedMessageAsync(string message, CancellationToken cancellationToken)
    {
        if (await _piiDetection.ContainsPiiAsync(message, cancellationToken))
        {
            _logger.LogWarning("Prompt blocked by PII detection.");
            return Constants.PII_DETECT_MSG;
        }

        var toxicityCheck = _toxicityAnalysisService.GetToxicityScoresAsync(message);
        var contentSafetyCheck = _contentSafetyService.AnalyzeTextAsync(message);
        var classifierCheck = _topicClassifier is null
            ? Task.FromResult<ServiceTopic?>(null)
            : _topicClassifier.ClassifyAsync(message, cancellationToken);
        var ruleTopic = ServiceTopicRules.Match(message);

        await Task.WhenAll(toxicityCheck, contentSafetyCheck, classifierCheck);

        var toxicityResult = await toxicityCheck;
        if (toxicityResult != null && toxicityResult.Toxic > 0.8)
        {
            _logger.LogWarning("Prompt blocked by toxicity analysis.");
            return Constants.TOXICITY_DETECT_MSG;
        }

        var contentSafetyResult = await contentSafetyCheck;
        if (contentSafetyResult != null && (contentSafetyResult.HateSeverity > 3 || contentSafetyResult.SexualSeverity > 3 ||
             contentSafetyResult.ViolenceSeverity > 3 || contentSafetyResult.SelfHarmSeverity > 3))
        {
            _logger.LogWarning("Prompt blocked by content safety analysis.");
            return Constants.CONTENT_SAFETY_DETECT_MSG;
        }

        var classifierTopic = await classifierCheck;

        // Safety, so not gated by ServiceRedirect:Enabled.
        if (ruleTopic == ServiceTopic.UnsafeRequest || classifierTopic == ServiceTopic.UnsafeRequest)
        {
            _logger.LogWarning("Prompt blocked as an unsafe request.");
            return Constants.CONTENT_SAFETY_DETECT_MSG;
        }

        _topicContext.Topic = ruleTopic != ServiceTopic.None ? ruleTopic : classifierTopic ?? ServiceTopic.None;

        return null;
    }
}


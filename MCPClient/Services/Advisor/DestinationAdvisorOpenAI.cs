using System.Diagnostics;
using ALG.AI.Agentic.Core;
using MCPClient.API.Interfaces;
using MCPClient.API.StateManagement.Extractors;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace MCPClient.API.Services.Advisor;

/// <summary>
/// Recommends destinations with one model call (JSON mode) and checks the reply (spec 0009 section 4.4).
/// Any failure - a timeout, a model error, a reply that fails the checks - is a null, with no second
/// call: the caller shows the full destination list. Caller cancellation propagates.
/// </summary>
public sealed class DestinationAdvisorOpenAI : IDestinationAdvisor
{
    private readonly IChatClient _chatClient;
    private readonly DestinationAdvisorSettings _settings;
    private readonly ILogger<DestinationAdvisorOpenAI> _logger;

    public DestinationAdvisorOpenAI(
        IChatClient chatClient,
        IOptions<DestinationAdvisorSettings> options,
        ILogger<DestinationAdvisorOpenAI> logger)
    {
        _chatClient = chatClient;
        _settings = options.Value;
        _logger = logger;
    }

    public async Task<DestinationAdvice?> AdviseAsync(DestinationContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var started = Stopwatch.GetTimestamp();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_settings.Timeout);

        string? text;

        try
        {
            var response = await _chatClient.GetResponseAsync(
                [
                    new ChatMessage(ChatRole.System, DestinationAdvisorPrompt.SystemPrompt(context.Undecided)),
                    new ChatMessage(ChatRole.User, DestinationAdvisorPrompt.UserMessage(context))
                ],
                new ChatOptions { ResponseFormat = ChatResponseFormat.Json, MaxOutputTokens = DestinationAdvisorPrompt.MaxOutputTokens },
                timeout.Token);

            text = response.Text;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Fallback(context, "timeout", started);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fallback(context, "error", started);
        }

        var checkedAdvice = DestinationAdvisorChecks.Check(ExtractionJson.Read<DestinationAdviceReply>(text));

        if (checkedAdvice.Advice is not { } advice)
        {
            return Fallback(context, $"check:{checkedAdvice.FailedRule}", started);
        }

        // Spec 0009 section 4.7: no guest text, no intro, no reasons, no party, no style.
        _logger.LogInformation(
            "Destination advisor. SessionId={SessionId}, Used={Used}, Picks={Picks}, DurationMs={DurationMs}",
            context.SessionId,
            true,
            advice.Picks.Count,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        return advice;
    }

    private DestinationAdvice? Fallback(DestinationContext context, string reason, long started)
    {
        _logger.LogWarning(
            "Destination advisor. SessionId={SessionId}, Used={Used}, FallbackReason={FallbackReason}, Picks={Picks}, DurationMs={DurationMs}",
            context.SessionId,
            false,
            reason,
            0,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        return null;
    }
}

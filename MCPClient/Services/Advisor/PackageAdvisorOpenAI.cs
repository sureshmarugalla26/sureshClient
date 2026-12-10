using System.Diagnostics;
using ALG.AI.Agentic.Core;
using MCPClient.API.Interfaces;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace MCPClient.API.Services.Advisor;

/// <summary>
/// Writes the advisor reply with one model call and checks it (spec 0007 section 4.7). Any failure -
/// a timeout, a model error, a reply that fails the checks - is a null: the caller shows the summary.
/// The reply is generated whole, never streamed, because a streamed reply could not be withdrawn
/// after a failed check.
/// </summary>
public sealed class PackageAdvisorOpenAI : IPackageAdvisor
{
    private readonly IChatClient _chatClient;
    private readonly PackageAdvisorSettings _settings;
    private readonly ILogger<PackageAdvisorOpenAI> _logger;

    public PackageAdvisorOpenAI(
        IChatClient chatClient,
        IOptions<PackageAdvisorSettings> options,
        ILogger<PackageAdvisorOpenAI> logger)
    {
        _chatClient = chatClient;
        _settings = options.Value;
        _logger = logger;
    }

    public async Task<string?> AdviseAsync(AdvisorInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var started = Stopwatch.GetTimestamp();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_settings.Timeout);

        string? reply;

        try
        {
            var response = await _chatClient.GetResponseAsync(
                [
                    new ChatMessage(ChatRole.System, PackageAdvisorPrompt.SystemPrompt()),
                    new ChatMessage(ChatRole.User, PackageAdvisorPrompt.Facts(input))
                ],
                new ChatOptions { MaxOutputTokens = PackageAdvisorPrompt.MaxOutputTokens },
                timeout.Token);

            reply = response.Text?.Trim();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Fallback("timeout", started);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fallback("error", started);
        }

        if (PackageAdvisorChecks.FailedRule(reply, input) is { } rule)
        {
            return Fallback($"check:{rule}", started);
        }

        // Spec 0007 section 4.9: no generated text, no guest text, no party.
        _logger.LogInformation(
            "Package advisor. AdvisorUsed={AdvisorUsed}, DurationMs={DurationMs}",
            true,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        return reply;
    }

    private string? Fallback(string reason, long started)
    {
        _logger.LogWarning(
            "Package advisor. AdvisorUsed={AdvisorUsed}, AdvisorFallbackReason={AdvisorFallbackReason}, DurationMs={DurationMs}",
            false,
            reason,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        return null;
    }
}

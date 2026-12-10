using System.Diagnostics;
using System.Text.Json;
using ALG.AI.Agentic.Core;
using MCPClient.API.Interfaces;
using MCPClient.API.Intent.Models;
using MCPClient.API.StateManagement.Extractors;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace MCPClient.API.Services.FollowUp;

/// <summary>
/// Spec 0013 section 4.6: one short JSON-mode call over the shared chat client that names the message's
/// service topic. It runs in the safety gate after the PII check, so it never sees PII. It never throws
/// except on a caller cancel: a timeout, an error or bad JSON is a null with a Warning that carries no text.
/// </summary>
public sealed class ServiceTopicClassifierOpenAI : IServiceTopicClassifier
{
    // The same whole-name, case-insensitive mapping as IntentService; None is never a topic.
    private static readonly string[] TopicNames =
        Enum.GetNames<ServiceTopic>().Where(name => name != nameof(ServiceTopic.None)).ToArray();

    private readonly IChatClient _chatClient;
    private readonly ServiceRedirectSettings _settings;
    private readonly ILogger<ServiceTopicClassifierOpenAI> _logger;

    public ServiceTopicClassifierOpenAI(
        IChatClient chatClient,
        IOptions<ServiceRedirectSettings> options,
        ILogger<ServiceTopicClassifierOpenAI> logger)
    {
        _chatClient = chatClient;
        _settings = options.Value;
        _logger = logger;
    }

    public async Task<ServiceTopic?> ClassifyAsync(string message, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_settings.ClassifierTimeout);

        string? text;

        try
        {
            var response = await _chatClient.GetResponseAsync(
                [
                    new ChatMessage(ChatRole.System, ServiceTopicPrompt.SystemPrompt()),
                    new ChatMessage(ChatRole.User, message)
                ],
                new ChatOptions { ResponseFormat = ChatResponseFormat.Json, MaxOutputTokens = ServiceTopicPrompt.MaxOutputTokens },
                timeout.Token);

            text = response.Text;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Fallback("timeout", started);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fallback($"error:{ex.GetType().Name}", started);
        }

        if (ExtractionJson.Read<TopicReply>(text) is not { } reply)
        {
            return Fallback("badJson", started);
        }

        var topic = MapTopic(reply.Topic);

        // Spec 0013: the topic label only; never the message.
        _logger.LogInformation(
            "Service topic classified. Topic={Topic}, DurationMs={DurationMs}",
            topic,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        return topic;
    }

    private ServiceTopic? Fallback(string reason, long started)
    {
        _logger.LogWarning(
            "Service topic classifier fell back. Reason={Reason}, DurationMs={DurationMs}",
            reason,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        return null;
    }

    private static ServiceTopic MapTopic(JsonElement? topic)
    {
        if (topic is not { ValueKind: JsonValueKind.String } element)
        {
            return ServiceTopic.None;
        }

        var name = element.GetString()?.Trim();
        var match = TopicNames.FirstOrDefault(candidate => string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase));

        return match is null ? ServiceTopic.None : Enum.Parse<ServiceTopic>(match);
    }

    private sealed class TopicReply
    {
        public JsonElement? Topic { get; set; }
    }
}

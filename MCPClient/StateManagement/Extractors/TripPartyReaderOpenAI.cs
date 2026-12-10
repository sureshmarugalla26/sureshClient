using System.Diagnostics;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;
using Microsoft.Extensions.AI;

namespace MCPClient.API.StateManagement.Extractors;

/// <summary>
/// Reads who is travelling, and why, from the guest's own words with one model call (spec 0007).
/// The timeout belongs to the caller, which cancels the token; a model error is a null read.
/// </summary>
public sealed class TripPartyReaderOpenAI : ITripPartyReader
{
    /// <summary>Enough for <c>{party, occasion, question}</c> with a 160-character question; caps a runaway reply.</summary>
    public const int MaxOutputTokens = 150;

    private readonly IChatClient _chatClient;
    private readonly ILogger<TripPartyReaderOpenAI> _logger;

    public TripPartyReaderOpenAI(IChatClient chatClient, ILogger<TripPartyReaderOpenAI> logger)
    {
        _chatClient = chatClient;
        _logger = logger;
    }

    public async Task<TripPartyRead?> ReadAsync(TripPartyContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var started = Stopwatch.GetTimestamp();

        try
        {
            var response = await _chatClient.GetResponseAsync(
                [
                    new ChatMessage(ChatRole.System, TripPartyReading.SystemPrompt(context)),
                    new ChatMessage(ChatRole.User, TripPartyReading.UserMessage(context))
                ],
                new ChatOptions { ResponseFormat = ChatResponseFormat.Json, MaxOutputTokens = MaxOutputTokens },
                cancellationToken);

            var read = TripPartyReading.Parse(response.Text);

            // Spec 0007 section 4.9: no guest text, no party, no occasion, no generated text.
            _logger.LogInformation(
                "Trip party read. Mode={Mode}, Read={Read}, DurationMs={DurationMs}",
                context.Mode,
                read is not null,
                (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);

            return read;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(
                "Trip party read failed. Mode={Mode}, Error={Error}",
                context.Mode,
                ex.GetType().Name);

            return null;
        }
    }
}

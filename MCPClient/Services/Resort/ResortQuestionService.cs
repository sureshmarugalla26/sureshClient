using MCPClient.API.Interfaces;
using MCPClient.API.Models.Resort;
using Microsoft.Extensions.AI;

namespace MCPClient.API.Services.Resort;

/// <summary>
/// Answers a question about one resort from its details only (spec 0006, second slice). One model
/// call, no tools: the facts are in the prompt, so the answer cannot drift to another resort.
/// </summary>
public sealed class ResortQuestionService : IResortQuestionService
{
    public const string NoAnswer = "Sorry, I couldn't answer that right now. Please try again.";

    private readonly IResortDetailsService _resortDetails;
    private readonly IChatClient _chatClient;
    private readonly TimeProvider _timeProvider;

    public ResortQuestionService(IResortDetailsService resortDetails, IChatClient chatClient, TimeProvider timeProvider)
    {
        _resortDetails = resortDetails;
        _chatClient = chatClient;
        _timeProvider = timeProvider;
    }

    public async Task<ResortAnswer?> AskAsync(string hotelCode, string? destinationCode, string question, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);

        var details = await _resortDetails.GetAsync(hotelCode, destinationCode, cancellationToken);

        if (details is null)
        {
            return null;
        }

        var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var response = await _chatClient.GetResponseAsync(
            [
                new ChatMessage(ChatRole.System, ResortQuestions.SystemPrompt(details, today)),
                new ChatMessage(ChatRole.User, question)
            ],
            new ChatOptions { ResponseFormat = ChatResponseFormat.Json },
            cancellationToken);

        return ResortQuestions.ParseAnswer(response.Text, question) ?? new ResortAnswer(NoAnswer);
    }
}

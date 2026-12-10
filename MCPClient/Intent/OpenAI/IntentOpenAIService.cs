
using System.Text.Json;
using Microsoft.Extensions.AI;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Interfaces;
using System.Text.Json.Serialization;
using MCPClient.API.Intent.Root;

namespace MCPClient.API.Intent.OpenAI;

public sealed class IntentOpenAIService : IIntentOpenAIService
{
    private readonly IChatClient _chatClient;
    private readonly ILogger<IntentOpenAIService> _logger;

    public IntentOpenAIService(
        IChatClient chatClient,
        ILogger<IntentOpenAIService> logger)
    {
        _chatClient = chatClient;
        _logger = logger;
    }

    public async Task<IntentResult?> DetectIntentAsync(
    string userPrompt,
    ConversationState? previousState = null,
    CancellationToken cancellationToken = default)
    {
        var previousContext =
       BuildPreviousContext(previousState);

        try
        {
            var messages = new List<ChatMessage>
            {
                new(
                    ChatRole.System,
                    IntentInstructions.SystemPrompt),

                new(
                    ChatRole.User,
                    $"""
                    Previous conversation context:

                    {previousContext}

                    Current user request:

                    {userPrompt}

                    Classify the CURRENT user request.

                    If the current request is a follow-up to the previous
                    conversation, use the previous context to understand
                    what the user means.

                    Do NOT automatically reuse the previous intent.

                    If the current request clearly represents a different
                    intent, classify it as the new intent.

                    Return JSON only.
                    """
                    )
            };

            var response = await _chatClient.GetResponseAsync(
                messages,
                cancellationToken: cancellationToken);

            var rawResponse = response.Text?.Trim();

            _logger.LogInformation(
                "Intent classifier response: {Response}",
                rawResponse);

            if (string.IsNullOrWhiteSpace(rawResponse))
            {
                return new IntentResult
                {
                    Intent = UserIntent.General,
                    Confidence = 0
                };
            }

            rawResponse = CleanJsonResponse(rawResponse);

            var result =
                        JsonSerializer.Deserialize<IntentResult>(
                            rawResponse,
                            new JsonSerializerOptions
                            {
                                PropertyNameCaseInsensitive = true,
                                Converters =
                                {
                                    new JsonStringEnumConverter()
                                }
                            });

            return result ?? new IntentResult
            {
                Intent = UserIntent.General,
                Confidence = 0
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error detecting user intent.");

            return new IntentResult
            {
                Intent = UserIntent.General,
                Confidence = 0
            };
        }
    }

    private static string CleanJsonResponse(string response)
    {
        response = response.Trim();

        if (response.StartsWith("```"))
        {
            var firstNewLine = response.IndexOf('\n');

            if (firstNewLine >= 0)
            {
                response = response[(firstNewLine + 1)..];
            }

            var closingFence = response.LastIndexOf("```");

            if (closingFence >= 0)
            {
                response = response[..closingFence];
            }
        }

        return response.Trim();
    }

    /// <summary>
    /// The previous intent as the model sees it. Spec 0013: a ServiceRedirect turn is shown as
    /// ServiceRequest, so the model never sees the routing-only label to echo back. Spec 0014: an
    /// OriginChange turn is shown as General, for the same reason.
    /// </summary>
    private static UserIntent PreviousIntent(ConversationState state) =>
        state.ResumesPackage
            ? UserIntent.Package
            : state.Intent switch
            {
                UserIntent.ServiceRedirect => UserIntent.ServiceRequest,
                UserIntent.OriginChange => UserIntent.General,
                var intent => intent
            };

    private static string BuildPreviousContext(
    ConversationState? state)
    {
        if (state == null)
            return "No previous conversation context.";

        return $"""
            Previous Intent:
            {PreviousIntent(state)}

            Previous Intent Confidence:
            {state.IntentConfidence}

            Pending Follow-up Question:
            {(string.IsNullOrWhiteSpace(state.FollowUpQuestion) ? "None" : state.FollowUpQuestion)}

            Resort Context:
            {(state.ResortState == null
                ? "None"
                : $"""
                HotelCode: {state.ResortState.HotelCode}
                DestinationCode: {state.ResortState.DestinationCode}
                HotelName: {state.ResortState.HotelName}
                SearchText: {state.ResortState.SearchText}
                DetailType: {state.ResortState.DetailType}
                """)}

            Package Context:
            {(state.PackageState == null
                ? "None"
                : $"""
                Origin: {state.PackageState.Origin}
                OriginCode: {state.PackageState.OriginCode}
                Destination: {state.PackageState.Destination}
                DestinationCode: {state.PackageState.DestinationCode}
                Month: {state.PackageState.Month}
                DepartureDate: {state.PackageState.DepartureDate}
                ReturnDate: {state.PackageState.ReturnDate}
                Nights: {state.PackageState.Nights}
                HotelName: {state.PackageState.HotelName}
                """)}

            Restaurant Menu Context:
            {(state.RestaurantMenuState == null
                ? "None"
                : $"""
                HotelName: {state.RestaurantMenuState.HotelName}
                HotelCode: {state.RestaurantMenuState.HotelCode}
                DestCode: {state.RestaurantMenuState.DestCode}
                Prompt: {state.RestaurantMenuState.Prompt}
                """)}
            """;
    }
}
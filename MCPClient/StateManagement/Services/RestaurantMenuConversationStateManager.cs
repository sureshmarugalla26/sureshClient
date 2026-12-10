using MCPClient.API.Intent.Interfaces;
using MCPClient.API.Intent.Root;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Services;

public class RestaurantMenuConversationStateManager
    : IRestaurantMenuConversationStateManager
{
    private readonly IConversationStateMemory _memory;
    private readonly IRestaurantMenuParamExtractService _parameterExtractor;

    public RestaurantMenuConversationStateManager(
        IConversationStateMemory memory,
        IRestaurantMenuParamExtractService parameterExtractor)
    {
        _memory = memory;
        _parameterExtractor = parameterExtractor;
    }

    public async Task<RestaurantMenuConversationState> BuildStateAsync(
        string sessionId,
        string userPrompt,
        CancellationToken cancellationToken = default)
    {
        var conversationState =
            _memory.Get(sessionId)
            ?? new ConversationState
            {
                SessionId = sessionId
            };

        var state =
            conversationState.RestaurantMenuState
            ?? new RestaurantMenuConversationState
            {
                SessionId = sessionId
            };

        var previousContext = new RestaurantMenuExtractionResult
        {
            HotelName = state.HotelName,
            HotelCode = state.HotelCode,
            DestCode = state.DestCode,
            Prompt = state.Prompt
        };

        var latest =
            await _parameterExtractor.ExtractAsync(
                userPrompt,
                previousContext,
                cancellationToken);

        state.HotelName =
            MergeValue(state.HotelName, latest.HotelName);

        state.HotelCode =
            MergeValue(state.HotelCode, latest.HotelCode);

        state.DestCode =
            MergeValue(state.DestCode, latest.DestCode);

        state.Prompt =
            MergeValue(state.Prompt, latest.Prompt);

        state.FilledArguments =
            CountFilledArguments(state);

        conversationState.RestaurantMenuState = state;

        _memory.Save(
            sessionId,
            conversationState);

        return state;
    }

    private static string? MergeValue(
        string? existingValue,
        string? newValue)
    {
        return string.IsNullOrWhiteSpace(newValue)
            ? existingValue
            : newValue;
    }

    private static int CountFilledArguments(
        RestaurantMenuConversationState state)
    {
        var count = 0;

        if (!string.IsNullOrWhiteSpace(state.HotelName))
            count++;

        if (!string.IsNullOrWhiteSpace(state.HotelCode))
            count++;

        if (!string.IsNullOrWhiteSpace(state.DestCode))
            count++;

        if (!string.IsNullOrWhiteSpace(state.Prompt))
            count++;

        return count;
    }
}
using MCPClient.API.Intent.Interfaces;
using MCPClient.API.Intent.Root;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Services;

public class ResortConversationStateManager
    : IResortConversationStateManager
{
    private readonly IConversationStateMemory _memory;
    private readonly IResortParamExtractService _parameterExtractor;

    public ResortConversationStateManager(
        IConversationStateMemory memory,
        IResortParamExtractService parameterExtractor)
    {
        _memory = memory;
        _parameterExtractor = parameterExtractor;
    }

    public async Task<ResortConversationState> BuildStateAsync(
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
            conversationState.ResortState
            ?? new ResortConversationState
            {
                SessionId = sessionId
            };

        var previousContext =
            new ResortExtractionResult
            {
                HotelCode = state.HotelCode,
                DestinationCode = state.DestinationCode,
                HotelName = state.HotelName,
                SearchText = state.SearchText,
                DetailType = state.DetailType
            };

        var latest =
            await _parameterExtractor.ExtractAsync(
                userPrompt,
                previousContext,
                cancellationToken);

        state.HotelCode =
            MergeValue(state.HotelCode, latest.HotelCode);

        state.DestinationCode =
            MergeValue(state.DestinationCode, latest.DestinationCode);

        state.HotelName =
            MergeValue(state.HotelName, latest.HotelName);

        state.SearchText =
            MergeValue(state.SearchText, latest.SearchText);

        state.DetailType =
            MergeValue(state.DetailType, latest.DetailType);

        state.FilledArguments =
            CountFilledArguments(state);

        conversationState.ResortState = state;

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
        ResortConversationState state)
    {
        var count = 0;

        if (!string.IsNullOrWhiteSpace(state.HotelCode))
            count++;

        if (!string.IsNullOrWhiteSpace(state.DestinationCode))
            count++;

        if (!string.IsNullOrWhiteSpace(state.HotelName))
            count++;

        if (!string.IsNullOrWhiteSpace(state.SearchText))
            count++;

        if (!string.IsNullOrWhiteSpace(state.DetailType))
            count++;

        return count;
    }
}
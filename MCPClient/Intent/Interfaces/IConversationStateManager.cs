
using MCPClient.API.Intent.Root;
using MCPClient.API.Interfaces;
using MCPClient.API.Models;

namespace MCPClient.API.Intent.Interfaces;
public interface IConversationStateManager
{
    Task<ConversationStateBuild> BuildStateAsync(
        string sessionId,
        string userPrompt,
        string origin,
        IChatEventSink sink,
        CancellationToken cancellationToken = default);

    /// <summary>As above, with the dates the calendar sent; they beat the model's reading of the text.</summary>
    Task<ConversationStateBuild> BuildStateAsync(
        string sessionId,
        string userPrompt,
        string origin,
        ChatRequestInputs? pickedDates,
        IChatEventSink sink,
        CancellationToken cancellationToken = default);
}
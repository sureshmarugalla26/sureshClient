
using MCPClient.API.Intent.Root;

namespace MCPClient.API.Intent.Interfaces;
public interface IConversationStateMemory
{
    ConversationState? Get(string sessionId);

    void Save(
        string sessionId,
        ConversationState state);

    void Remove(string sessionId);
}
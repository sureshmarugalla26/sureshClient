

using Microsoft.Extensions.Caching.Memory;
using MCPClient.API.Memory;

namespace MCPClient.API.Interfaces
{
   public interface IConversationMemory
    {
        ConversationState Get(string sessionId);

        void Save(
            string sessionId,
            ConversationState state);

        bool Exists(string sessionId);

        void Remove(string sessionId);

    }
}
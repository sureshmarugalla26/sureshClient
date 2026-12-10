using Microsoft.Extensions.Caching.Memory;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.Intent.Interfaces;
namespace MCPClient.API.Intent.Root;

public sealed class ConversationStateMemory : IConversationStateMemory
{
    private readonly IMemoryCache _memoryCache;

    public ConversationStateMemory(
        IMemoryCache memoryCache)
    {
        _memoryCache = memoryCache;
    }

    public ConversationState? Get(string sessionId)
    {
        return _memoryCache.TryGetValue(
            sessionId,
            out ConversationState? state)
            ? state
            : null;
    }

    public void Save(
        string sessionId,
        ConversationState state)
    {
        _memoryCache.Set(sessionId, state);
    }

    public void Remove(string sessionId)
    {
        _memoryCache.Remove(sessionId);
    }
}






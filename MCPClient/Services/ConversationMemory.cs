
using Microsoft.Extensions.Caching.Memory;
using MCPClient.API.Interfaces;
using MCPClient.API.Memory;


namespace MCPClient.API.Services
{
    public class ConversationMemory: IConversationMemory
    {
        private readonly IMemoryCache _cache;

        private static readonly TimeSpan Expiration =
            TimeSpan.FromHours(2);

        public ConversationMemory(IMemoryCache cache)
        {
            _cache = cache;
        }

        public ConversationState Get(string sessionId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

            return _cache.Get<ConversationState>(sessionId)
                ?? new ConversationState
                {
                    SessionId = sessionId
                };
        }

        public void Save(
            string sessionId,
            ConversationState state)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

            ArgumentNullException.ThrowIfNull(state);

            state.SessionId = sessionId;

            _cache.Set(
                sessionId,
                state,
                new MemoryCacheEntryOptions
                {
                    SlidingExpiration = Expiration
                });
        }

        public bool Exists(string sessionId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

            return _cache.TryGetValue(
                sessionId,
                out _);
        }

        public void Remove(string sessionId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

            _cache.Remove(sessionId);
        }

       

    }
}
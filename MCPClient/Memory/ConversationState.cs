

namespace MCPClient.API.Memory
{

    public class ConversationState
    {
        public string SessionId { get; set; } = string.Empty;

        public List<ConversationMessage> Messages { get; set; } = [];

        public Dictionary<string, string> Context { get; set; } = [];
    }

    public class ConversationMessage
    {
        public string Role { get; set; } = string.Empty;

        public string Content { get; set; } = string.Empty;

        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }

}
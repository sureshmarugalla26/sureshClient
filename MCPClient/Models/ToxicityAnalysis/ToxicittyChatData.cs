using MCPClient.API.Models.Chat;

namespace MCPClient
{
    public class ToxicittyChatData
    {
        public string User { get; set; } = "";
        public string Assistant { get; set; } = "";
        public ICollection<Package>? Packages { get; set; }
    }

    public class ToxicittyHotelChatData
    {
        public string sessionId { get; set; } = "";
        public string assistantReply { get; set; } = "";
    }
}

namespace MCPClient.API.StateManagement.Models;

public class ResortConversationState
{
    public string? SessionId { get; set; }

    public string? HotelCode { get; set; }

    public string? DestinationCode { get; set; }

    public string? HotelName { get; set; }

    public string? SearchText { get; set; }

    public string? DetailType { get; set; }

    public int FilledArguments { get; set; }
}
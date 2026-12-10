namespace MCPClient.API.StateManagement.Models;

public class RestaurantMenuConversationState
{
    public string? SessionId { get; set; }

    public string? HotelName { get; set; }

    public string? HotelCode { get; set; }

    public string? DestCode { get; set; }

    public string? Prompt { get; set; }

    public int FilledArguments { get; set; }
}
namespace MCPClient.API.StateManagement.Models;

/// <summary>What the party reader found: who travels, why, and a question in Shelly's words.</summary>
public sealed record TripPartyRead(Party? Party, Occasion? Occasion, string? Question);

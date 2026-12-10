namespace MCPClient.API.StateManagement.Models;

/// <summary>
/// What the party reader is given: the guest's message, the mode, whether the party question was
/// asked last turn, the known destination and "when" (for wording only), and what is stored.
/// </summary>
public sealed record TripPartyContext(
    string Message,
    TripPartyMode Mode,
    bool AskedLastTurn,
    string? Destination,
    string? When,
    Party? Party,
    Occasion? Occasion);

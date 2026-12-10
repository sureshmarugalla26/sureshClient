namespace MCPClient.API.Services.Advisor;

/// <summary>
/// What the destination advisor knows of the trip (spec 0009 section 4.3). <paramref name="Party"/> is
/// <c>PackageParty.Describe</c> of the stored party and occasion, or null. <paramref name="Undecided"/> is
/// true when the guest tapped "Not sure yet" this turn (spec 0009 rev 12).
/// </summary>
public sealed record DestinationContext(
    string SessionId,
    string GuestMessage,
    string? OriginCode,
    string? When,
    string? Nights,
    string? Party,
    string? Style,
    bool Undecided = false);

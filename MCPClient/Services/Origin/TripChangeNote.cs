namespace MCPClient.API.Services.Origin;

/// <summary>
/// Spec 0014: the line that opens a package reply when an already-searched trip is searched again from a
/// new origin or to a new destination ("Your origin is now San Jose (SJC)."). Null when neither changed,
/// so every other reply is left as it was. Pure.
/// </summary>
public static class TripChangeNote
{
    public static string? Build(
        string? previousOrigin,
        string? origin,
        string? previousDestination,
        string? destination,
        OriginCatalog? catalog,
        string? previousDestinationCode = null,
        string? destinationCode = null)
    {
        var originChanged = Changed(previousOrigin, origin);

        // Codes first when both turns have one: "Antigua" and "Antigua and Barbuda" are one place.
        var destinationChanged =
            !string.IsNullOrWhiteSpace(previousDestinationCode) && !string.IsNullOrWhiteSpace(destinationCode)
                ? Changed(previousDestinationCode, destinationCode) && !string.IsNullOrWhiteSpace(destination)
                : Changed(previousDestination, destination);

        var originText = originChanged ? catalog?.Display(origin!.Trim()) ?? origin!.Trim() : null;
        var destinationText = destinationChanged ? destination!.Trim() : null;

        return (originText, destinationText) switch
        {
            ({ } from, { } to) => $"Your origin is now {from} and your destination is now {to}.",
            ({ } from, null) => $"Your origin is now {from}.",
            (null, { } to) => $"Your destination is now {to}.",
            _ => null
        };
    }

    // A first value is not a change: there was nothing to change from.
    private static bool Changed(string? previous, string? current) =>
        !string.IsNullOrWhiteSpace(previous)
        && !string.IsNullOrWhiteSpace(current)
        && !string.Equals(previous.Trim(), current.Trim(), StringComparison.OrdinalIgnoreCase);
}

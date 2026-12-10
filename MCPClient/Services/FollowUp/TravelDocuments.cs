using System.Text.RegularExpressions;

namespace MCPClient.API.Services.FollowUp;

/// <summary>
/// The fixed answer to a passport question. A U.S. passport is required for every destination except
/// Puerto Rico and the U.S. Virgin Islands, which are U.S. territories; the U.S. Virgin Islands reply is
/// the business's exact wording. The place is the one the message names, else the trip's destination,
/// else the general rule. Only a pure requirement question is answered here: one that also asks for a
/// trip ("Cancun in March, do I need a passport?") or is about something else ("I lost my passport")
/// goes the normal way. Pure.
/// </summary>
public static class TravelDocuments
{
    public const string UsVirginIslandsLine =
        "U.S. passports are not required for travel to the U.S. Virgin Islands, as it is a U.S. territory.";

    public const string PuertoRicoLine =
        "U.S. passports are not required for travel to Puerto Rico, as it is a U.S. territory.";

    public const string GeneralLine =
        "A valid U.S. passport is required for all our destinations, except Puerto Rico and the U.S. Virgin Islands, where a passport is not required as they are U.S. territories.";

    private const string PuertoRico = "Puerto Rico";
    private const string UsVirginIslands = "the U.S. Virgin Islands";

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    // "passport" (also "pasport", "pass port"), or the travel documents / ID needed.
    private static readonly Regex Document = Rule(
        @"\bpass?\s?ports?\b|\btravel\s+(?:documents?|docs?)\b|\bwhat\s+(?:documents?|docs|id|identification)\b");

    // Asks whether one is needed.
    private static readonly Regex Requirement = Rule(
        @"\?|\b(?:need|needs|needed|require|required|requirements?|necessary|mandatory|bring|carry|without|valid|must|should|enough|ok|okay)\b"
        + @"|\b(?:have|has)\s+to\b|\b(?:do|does|is|can)\s+(?:i|we|you|it|a|my|one)\b");

    // About the passport itself, not whether one is needed: the model answers those.
    private static readonly Regex OtherPassportTopic = Rule(
        @"\b(?:lost|stolen|renew\w*|apply|applying|application|photos?|numbers?|expir\w*|damaged|fees?|costs?|office|appointment|how\s+long|process\w*|name\s+change)\b");

    // Also a trip request: the package flow reads it.
    private static readonly Regex TripRequest = Rule(
        @"\b(?:packages?|deals?|book|booking|reserve|reservation|resorts?|hotels?|flights?|all[\s-]?inclusive|nights?|weeks?)\b"
        + @"|\b(?:january|february|march|april|june|july|august|september|october|november|december|jan|feb|apr|jun|jul|aug|sept?|oct|nov|dec)\b"
        + @"|\b\d+\s*(?:days?|nights?)\b");

    // The British Virgin Islands first, so their "virgin islands" is not read as the U.S. ones.
    private static readonly Regex BritishVirginIslands = Rule(@"\b(?:british\s+virgin\s+islands?|bvi|tortola|virgin\s+gorda)\b");

    // Places, in the message's normal form (lower case, no dots, "saint" as "st"). True: a U.S. territory.
    private static readonly (Regex Pattern, string Name, bool Territory)[] Places =
    [
        (Rule(@"\b(?:us\s?virgin\s+islands?|usvi|american\s+virgin\s+islands?|virgin\s+islands?|st\s+thomas|st\s+croix|st\s+john|charlotte\s+amalie)\b"), UsVirginIslands, true),
        (Rule(@"\b(?:puerto\s+rico|san\s+juan|vieques|culebra)\b"), PuertoRico, true),
        (Rule(@"\bantigua\b"), "Antigua", false),
        (Rule(@"\baruba\b"), "Aruba", false),
        (Rule(@"\bcura[cç]ao\b"), "Curacao", false),
        (Rule(@"\bcozumel\b"), "Cozumel", false),
        (Rule(@"\b(?:cancun|riviera\s+maya|playa\s+del\s+carmen|tulum|isla\s+mujeres)\b"), "Cancun", false),
        (Rule(@"\b(?:jamaica|montego\s+bay|negril|ocho\s+rios)\b"), "Jamaica", false),
        (Rule(@"\b(?:bahamas|nassau|paradise\s+island)\b"), "the Bahamas", false),
        (Rule(@"\b(?:turks|caicos|providenciales)\b"), "Turks and Caicos", false),
        (Rule(@"\b(?:dominican\s+republic|punta\s+cana|puerto\s+plata)\b"), "the Dominican Republic", false),
        (Rule(@"\b(?:puerto\s+vallarta|nuevo\s+vallarta|riviera\s+nayarit)\b"), "Puerto Vallarta", false),
        (Rule(@"\b(?:los\s+cabos|cabo|cabo\s+san\s+lucas)\b"), "Los Cabos", false),
        (Rule(@"\b(?:st\s+martin|st\s+maarten|sint\s+maarten)\b"), "St. Martin / St. Maarten", false),
        (Rule(@"\bmexico\b"), "Mexico", false)
    ];

    // The trip's destination code, when the message names no place.
    private static readonly Dictionary<string, (string Name, bool Territory)> TripPlaces = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ANU"] = ("Antigua", false),
        ["AUA"] = ("Aruba", false),
        ["CUN"] = ("Cancun", false),
        ["CUR"] = ("Curacao", false),
        ["CZM"] = ("Cozumel", false),
        ["MBJ"] = ("Jamaica", false),
        ["NAS"] = ("the Bahamas", false),
        ["PLS"] = ("Turks and Caicos", false),
        ["POP"] = ("the Dominican Republic", false),
        ["PUJ"] = ("the Dominican Republic", false),
        ["PVR"] = ("Puerto Vallarta", false),
        ["SJD"] = ("Los Cabos", false),
        ["SJU"] = (PuertoRico, true),
        ["SXM"] = ("St. Martin / St. Maarten", false)
    };

    /// <summary>
    /// The answer to a pure passport-requirement question, or null when the message is not one.
    /// <paramref name="tripDestinationCode"/> is the trip's destination, used when no place is named.
    /// </summary>
    public static string? Answer(string? message, string? tripDestinationCode)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        try
        {
            var text = Normalise(message);

            if (!Document.IsMatch(text)
                || !Requirement.IsMatch(text)
                || OtherPassportTopic.IsMatch(text)
                || TripRequest.IsMatch(text))
            {
                return null;
            }

            var places = new List<(string Name, bool Territory)>();

            if (BritishVirginIslands.IsMatch(text))
            {
                places.Add(("the British Virgin Islands", false));
                text = BritishVirginIslands.Replace(text, " ");
            }

            places.AddRange(Places.Where(place => place.Pattern.IsMatch(text)).Select(place => (place.Name, place.Territory)));

            if (places.Count == 0
                && !string.IsNullOrWhiteSpace(tripDestinationCode)
                && TripPlaces.TryGetValue(tripDestinationCode.Trim(), out var tripPlace))
            {
                places.Add(tripPlace);
            }

            return places.Count == 0 ? GeneralLine : Compose(places);
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static string Compose(List<(string Name, bool Territory)> places)
    {
        var territories = places.Where(p => p.Territory).Select(p => p.Name).Distinct().ToList();
        var others = places.Where(p => !p.Territory).Select(p => p.Name).Distinct().ToList();

        string? territoryLine = territories.Count switch
        {
            0 => null,
            1 when territories[0] == UsVirginIslands => UsVirginIslandsLine,
            1 => PuertoRicoLine,
            _ => "U.S. passports are not required for travel to Puerto Rico or the U.S. Virgin Islands, as they are U.S. territories."
        };

        if (others.Count == 0)
        {
            return territoryLine!;
        }

        var required = $"a valid U.S. passport is required for travel to {Join(others)}.";

        return territoryLine is null
            ? "Yes, " + required
            : territoryLine + " A" + required[1..];
    }

    private static string Join(List<string> names) =>
        names.Count == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];

    private static string Normalise(string message)
    {
        var lower = message.ToLowerInvariant().Replace(".", string.Empty, StringComparison.Ordinal);

        return Regex.Replace(lower, @"\bsaint\b", "st", RegexOptions.None, MatchTimeout);
    }

    private static Regex Rule(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);
}

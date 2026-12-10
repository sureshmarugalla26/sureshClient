using System.Text.RegularExpressions;

namespace MCPClient.API.Services.Origin;

/// <summary>A message that changes the origin: the airport it names, or null when that airport is not offered.</summary>
public sealed record OriginRecognition(OriginMatch? Match, IReadOnlyList<OriginMatch>? Choices = null)
{
    public bool Found => Match is not null;

    /// <summary>The words fit several airports ("Hawaii"): the guest is asked which, from <see cref="Choices"/>.</summary>
    public bool Ambiguous => Match is null && Choices is { Count: > 1 };
}

/// <summary>
/// Spec 0014 section 4.3: whether a whole message asks to change the departure origin ("change origin
/// to MLI", "fly from Atlanta", "I'm flying out of Newark please"). A trip request that names an origin
/// ("fly from Atlanta to Cancun in March") is not one; it goes to the package extraction. Pure.
/// </summary>
public static class OriginChangeRequest
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(100);

    private static readonly Regex LeadingFiller = new(
        @"^(?:(?:please|pls|can\s+you|could\s+you|can\s+i|i\s+want\s+to|i'?d\s+like\s+to|i\s+would\s+like\s+to|actually|ok|okay|hey|now|so)\b[\s,]*)+",
        Options, Timeout);

    private static readonly Regex TrailingFiller = new(
        @"(?:[\s,]+(?:please|pls|instead|now|thanks|thank\s+you))+$",
        Options, Timeout);

    /// <summary>
    /// "change my origin to MLI", "switch departure airport to bos", "set home airport to Denver",
    /// "change origin from JFK to Tampa", and "change origin Tampa" (no "to": group <c>to</c> is empty).
    /// </summary>
    private static readonly Regex ChangeCue = new(
        @"^(?:change|switch|set|update|ch[a-z]{3,5})\s+(?:my\s+|the\s+)?(?:origin(?:\s+(?:city|airport))?|departure(?:\s+(?:city|airport))?|home\s+airport|departing\s+airport|starting\s+city)\s+(?:from\s+.+?\s+)?(?<to>to\s+)?(?<x>.+)$",
        Options, Timeout);

    /// <summary>"fly from Atlanta", "I'm flying out of Newark", "we are departing from Boston".</summary>
    private static readonly Regex FlyCue = new(
        @"^(?:i'?m\s+|i\s+am\s+|we'?re\s+|we\s+are\s+)?(?:flying|fly|departing|depart|leaving)\s+(?:out\s+)?(?:of|from)\s+(?<x>.+)$",
        Options, Timeout);

    /// <summary>"my origin is Denver", "origin: MLI".</summary>
    private static readonly Regex OriginIsCue = new(
        @"^(?:my\s+)?origin\s*(?:is|:)?\s+(?<x>.+)$",
        Options, Timeout);

    /// <summary>Words that make the airport text a trip request, not an airport.</summary>
    private static readonly HashSet<string> TripWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "to", "in", "for", "on", "with", "and", "or",
        "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december",
        "jan", "feb", "mar", "apr", "jun", "jul", "aug", "sep", "sept", "oct", "nov", "dec",
        "night", "nights", "trip", "vacation", "package", "packages"
    };

    private const int MaxAirportWords = 4;

    /// <summary>Asked when the words fit several airports; its options are the airports' display names.</summary>
    public const string ChoiceQuestion = "Which airport are you flying from?";

    /// <summary>
    /// The answer to <see cref="ChoiceQuestion"/>: the picked option ("Hawaii-Maui (OGG)") or a typed
    /// airport ("Maui"), with no cue phrase needed. Null when that question was not just asked, or the
    /// message names no airport (the guest moved on).
    /// </summary>
    public static OriginRecognition? RecogniseChoice(string? message, string? pendingQuestion, OriginCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        if (!catalog.Enabled
            || string.IsNullOrWhiteSpace(message)
            || !string.Equals(pendingQuestion, ChoiceQuestion, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            var text = message.Trim().Replace('’', '\'').TrimEnd('.', '!', '?', ' ');
            text = LeadingFiller.Replace(text, string.Empty);
            text = TrailingFiller.Replace(text, string.Empty).TrimEnd('.', '!', '?', ',', ' ');

            var candidates = catalog.Candidates(text);

            // A picked option ("New York - La Guardia (LGA)") names its code, so its length does not
            // matter; typed words are an airport only when short and free of trip words.
            var pickedOption = StripCode(text) != text;

            return candidates.Count == 0 || (!pickedOption && !IsAirportText(text))
                ? null
                : ToRecognition(candidates);
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static OriginRecognition ToRecognition(IReadOnlyList<OriginMatch> candidates) =>
        candidates.Count == 1 ? new(candidates[0]) : new(null, candidates);

    // "Hawaii-Kona-Island of Hawaii (KOA)" -> "Hawaii-Kona-Island of Hawaii".
    private static string StripCode(string text) =>
        Regex.Replace(text, @"\s*\([A-Za-z]{3}\)\s*$", string.Empty, RegexOptions.None, Timeout);

    /// <summary>Null when <paramref name="message"/> is not an origin change; otherwise what it names.</summary>
    public static OriginRecognition? Recognise(string? message, OriginCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        if (!catalog.Enabled || string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        try
        {
            var text = message.Trim().Replace('’', '\'');
            var isQuestion = text.EndsWith('?');

            text = text.TrimEnd('.', '!', '?', ' ');
            text = LeadingFiller.Replace(text, string.Empty);
            text = TrailingFiller.Replace(text, string.Empty).TrimEnd('.', '!', '?', ',', ' ');

            string? airport = null;
            var mustResolve = false;

            if (ChangeCue.Match(text) is { Success: true } change)
            {
                airport = change.Groups["x"].Value;

                // Without "to" ("change origin Tampa") the words may be something else ("change departure
                // date"), so it counts only when it names an offered airport.
                mustResolve = !change.Groups["to"].Success;
            }
            else if (FlyCue.Match(text) is { Success: true } fly)
            {
                // "Can we fly from Atlanta?" asks; it does not change anything.
                if (isQuestion)
                {
                    return null;
                }

                airport = fly.Groups["x"].Value;
            }
            else if (OriginIsCue.Match(text) is { Success: true } origin)
            {
                airport = origin.Groups["x"].Value;
            }

            if (airport is null || !IsAirportText(airport))
            {
                return null;
            }

            // Every airport the words could mean: one is set, several are asked about.
            var candidates = catalog.Candidates(airport);

            if (candidates.Count == 0)
            {
                return mustResolve ? null : new OriginRecognition(null);
            }

            return ToRecognition(candidates);
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static bool IsAirportText(string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        return words.Length is >= 1 and <= MaxAirportWords
            && !text.Any(char.IsAsciiDigit)
            && !words.Any(word => TripWords.Contains(word.Trim(',', '.')));
    }
}

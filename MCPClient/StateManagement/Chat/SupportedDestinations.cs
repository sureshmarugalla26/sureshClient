using System.Text.RegularExpressions;

namespace MCPClient.API.StateManagement.Chat;

/// <summary>
/// Whether a destination the model read from a package request is one we sell (<see cref="PackageVocabulary.Destinations"/>).
/// A sold name, any part of it, or a common name for the same place ("Cabo", "Riviera Maya", "Bahamas",
/// "Negril") is supported; so is a wish that names no place ("somewhere warm", "the Caribbean"), which the
/// normal questions handle. Any other place ("Goa", "Barbados") is not offered. A name a typo or two off a
/// sold one ("Cancn", "Punta Kana") is read as that name first (<see cref="Correct"/>). Pure.
/// </summary>
public static class SupportedDestinations
{
    /// <summary>The reply to an unsupported destination; its options are <see cref="PackageVocabulary.TrendingDestinations"/>.</summary>
    public const string UnsupportedQuestion =
        "Sorry, we don't offer packages to that destination yet. Here are our trending destinations - where would you like to go?";

    // Other names for the sold places, as a guest would write them.
    private static readonly string[] Aliases =
    [
        "Riviera Maya", "Playa del Carmen", "Tulum", "Isla Mujeres", "Puerto Morelos", "Costa Mujeres",
        "Cabo", "Cabo San Lucas", "San Jose del Cabo",
        "Puerto Vallarta", "Riviera Nayarit", "Nuevo Vallarta", "Vallarta",
        "Bahamas", "The Bahamas", "Paradise Island", "Nassau",
        "Jamaica", "Negril", "Ocho Rios", "Montego Bay", "Runaway Bay",
        "Dominican Republic", "Punta Cana", "Bavaro", "Cap Cana", "Uvero Alto", "Puerto Plata", "Sosua", "Cabarete",
        "Puerto Rico", "San Juan",
        "St Martin", "St Maarten", "Sint Maarten", "SaintMartin", "SaintMaarten", "St Martin St Maarten",
        "Turks and Caicos", "Turks Caicos", "Turks", "Caicos", "Providenciales", "Provo",
        "Antigua", "Aruba", "Curacao", "Cozumel", "Cancun", "Los Cabos"
    ];

    // A wish, not a place: "somewhere warm", "the Caribbean", "a beach", "Mexico".
    private static readonly Regex Vague = new(
        @"\b(?:any|some|somewhere|anywhere|where|beach(?:es)?|island|islands|tropical|tropics|warm|sunny|sun|caribbean|mexico|surprise|best|popular|trending|cheap|cheapest|recommend\w*|suggest\w*|all[\s-]?inclusive|destination|destinations|vacation|holiday|place)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private static readonly Regex NotAlphanumeric = new(
        @"[^a-z0-9]", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private static readonly Regex Words = new(
        @"[^\p{L}\p{N}&]+", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    // Normalised key -> the name as written ("puntacana" -> "Punta Cana"); a listed name before an alias.
    private static readonly Dictionary<string, string> Spellings = BuildSpellings();

    private static readonly string[] Known = Spellings.Keys.ToArray();

    /// <summary>
    /// True when the request names a place we do not sell: a destination code that is not listed, or a
    /// name that is neither a sold name, a part of one, nor another name for one.
    /// </summary>
    public static bool IsUnsupported(string? name, string? code)
    {
        var trimmedCode = code?.Trim();

        if (!string.IsNullOrEmpty(trimmedCode))
        {
            return !PackageVocabulary.DestinationCodes.Contains(trimmedCode, StringComparer.OrdinalIgnoreCase);
        }

        var text = name?.Trim();

        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        try
        {
            if (Vague.IsMatch(text) && !Mentions(Normalise(text)))
            {
                return false;
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }

        return !Mentions(Normalise(text));
    }

    /// <summary>
    /// The sold name <paramref name="name"/> was meant to be when it is a typo or two off one ("Cancn",
    /// "Punta Kana", "Montego Bey", "Curaçao" -> "Cancun", "Punta Cana", "Montego Bay", "Curacao"); null when
    /// it already names a sold place, names none closely, or is equally close to two.
    /// </summary>
    public static string? Correct(string? name)
    {
        var text = name?.Trim();

        if (string.IsNullOrEmpty(text) || Mentions(Normalise(text)))
        {
            return null;
        }

        string[] words;

        try
        {
            words = Words.Split(text).Where(word => word.Length > 0).ToArray();
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }

        // The whole name first, then each pair of words ("Montego Bey" is one name in two words), then each
        // word ("Cancn, Mexico"): "Puerto Vallarte" is Puerto Vallarta, not the "Vallarta" its last word is near.
        return Typos.Closest([Normalise(text)], Spellings)
            ?? Typos.Closest(words.Zip(words.Skip(1), (first, second) => Normalise(first + second)), Spellings)
            ?? Typos.Closest(words.Select(Normalise), Spellings);
    }

    // The name is a known key, or contains one ("Cancun, Mexico", "Punta Cana Dominican Republic").
    private static bool Mentions(string key) =>
        key.Length > 0 && Known.Any(known => key == known || key.Contains(known, StringComparison.Ordinal));

    private static Dictionary<string, string> BuildSpellings()
    {
        var spellings = new Dictionary<string, string>(StringComparer.Ordinal);

        var names = PackageVocabulary.Destinations
            .SelectMany(entry => entry.Split([" - ", " / ", " & "], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Append(entry))
            .Where(name => Normalise(name).Length > 3)
            .Concat(Aliases);

        foreach (var name in names)
        {
            spellings.TryAdd(Normalise(name), name);
        }

        return spellings;
    }

    private static string Normalise(string text)
    {
        var lower = Typos.WithoutAccents(text).ToLowerInvariant().Replace("&", "and", StringComparison.Ordinal);
        lower = Regex.Replace(lower, @"\bsaint\b", "st", RegexOptions.None, TimeSpan.FromMilliseconds(100));

        return NotAlphanumeric.Replace(lower, string.Empty);
    }
}

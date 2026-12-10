namespace MCPClient.API.StateManagement.Chat;

/// <summary>
/// Spec 0015: typed hotel themes, amenities and activities are kept only when they are entries of
/// <see cref="PackageVocabulary"/> (the one canonical spelling), mapped through a small fixed synonym
/// table, or a typo or two off one of those (<see cref="Typos"/>); anything else is dropped. Pure and
/// static; never logs the words.
/// </summary>
public static class PackageFilterValues
{
    public enum Field
    {
        Themes,
        Amenities,
        Activities
    }

    // Typed words (any of) -> list entry. Party and occasion words (honeymoon, romantic, couples,
    // adults, kids, family friendly) are deliberately absent: the party read owns those themes.
    private static readonly Dictionary<Field, (string[] Typed, string Entry)[]> Synonyms = new()
    {
        [Field.Themes] =
        [
            (["all inclusive", "ai"], "All-Inclusive"),
            // Spec 0015 rev 6: "adults" alone stays out - it is a party size ("2 adults").
            (["adult only", "adult-only", "no kids", "no children", "kid free", "kids free", "child free"], "Adults Only"),
            (["beach", "beachfront", "beach front", "on beach"], "On the Beach"),
            (["casino", "gambling"], "Gaming"),
            (["scuba"], "Diving"),
            (["snorkelling"], "Snorkeling")
        ],
        [Field.Amenities] =
        [
            (["swimming pool"], "Pool"),
            (["kids club", "kids program", "children program"], "Children's Programs"),
            (["gym", "fitness center", "fitness"], "Exercise Gym"),
            (["shuttle", "airport transfer"], "Airport Shuttle"),
            (["pet friendly", "pets"], "Pets Allowed"),
            (["beach front", "on the beach"], "Beachfront"),
            (["bar", "lounge"], "Cocktail Lounge")
        ],
        [Field.Activities] =
        [
            (["snorkeling", "snorkelling", "scuba", "diving"], "Snorkeling/Scuba"),
            (["kids activities", "children activities", "children activites"], "Children's Activities"),
            (["tours", "sightseeing"], "Sightseeing Tours"),
            (["casino"], "Gambling"),
            (["gym", "fitness"], "Sports/Gym"),
            (["surfing", "windsurfing"], "Surfing/Wind Sailing"),
            (["mini golf", "minature golf"], "Miniature Golf"),
            (["horse riding", "horseback"], "Horseback Riding")
        ]
    };

    /// <summary>The list entry each field's synonyms map to, read-only (so a test can hold them to the list).</summary>
    public static IReadOnlyDictionary<Field, IReadOnlyList<string>> SynonymTargets { get; } =
        Synonyms.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)pair.Value.Select(synonym => synonym.Entry).ToArray());

    private static readonly Dictionary<Field, Dictionary<string, string>> Lookups = BuildLookups();

    /// <summary>
    /// The list entries the comma-separated <paramref name="value"/> names, in the guest's order without
    /// duplicates, joined ", "; null when none match.
    /// </summary>
    public static string? ToList(string? value, Field field) => ToList(value, field, out _);

    /// <param name="dropped">How many non-empty parts matched no list entry (duplicates are not drops).</param>
    public static string? ToList(string? value, Field field, out int dropped)
    {
        dropped = 0;

        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var lookup = Lookups[field];
        var found = new List<string>();

        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var key = Normalise(WithoutPlaceWord(part));

            if (key.Length == 0)
            {
                continue;
            }

            // "swiming pool", "snorkling": a typo or two off one entry or synonym is that entry; a word
            // equally close to two ("Dving": Diving or Dining?) is not guessed.
            var entry = lookup.TryGetValue(key, out var exact) ? exact : Typos.Closest([key], lookup);

            if (entry is null)
            {
                dropped++;
                continue;
            }

            if (!found.Contains(entry, StringComparer.Ordinal))
            {
                found.Add(entry);
            }
        }

        return found.Count == 0 ? null : string.Join(", ", found);
    }

    private static readonly string[] PlaceWords = ["resort", "resorts", "hotel", "hotels", "property", "properties"];

    // Spec 0015 rev 6: "adults only resort" names the theme, not a place; the word is dropped when
    // something is left before it.
    private static string WithoutPlaceWord(string part)
    {
        var words = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return words.Length > 1 && PlaceWords.Contains(words[^1], StringComparer.OrdinalIgnoreCase)
            ? string.Join(' ', words[..^1])
            : part;
    }

    // Lower-case, letters and digits only, at most one trailing "s" dropped: "Pet's Allowed" and
    // "Pets Allowed" meet, "adults-only" is "Adults Only", "pools" is "Pool".
    private static string Normalise(string text)
    {
        var letters = new string(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        return letters.Length > 1 && letters[^1] == 's' ? letters[..^1] : letters;
    }

    private static Dictionary<Field, Dictionary<string, string>> BuildLookups()
    {
        var lists = new Dictionary<Field, IReadOnlyList<string>>
        {
            [Field.Themes] = PackageVocabulary.HotelThemes,
            [Field.Amenities] = PackageVocabulary.Amenities,
            [Field.Activities] = PackageVocabulary.Activities
        };

        var result = new Dictionary<Field, Dictionary<string, string>>();

        foreach (var (field, list) in lists)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);

            // Same text first, so a synonym can never shadow a list entry.
            foreach (var entry in list)
            {
                map.TryAdd(Normalise(entry), entry);
            }

            foreach (var (typed, entry) in Synonyms[field])
            {
                foreach (var word in typed)
                {
                    map.TryAdd(Normalise(word), entry);
                }
            }

            result[field] = map;
        }

        return result;
    }
}

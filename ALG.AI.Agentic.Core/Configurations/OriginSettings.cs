namespace ALG.AI.Agentic.Core;

/// <summary>
/// Spec 0014 section 4.5: the departure airports a guest may change to from the chat. The list is one
/// string, so an environment that sets it replaces it (the binder would only ever grow a dictionary).
/// </summary>
public sealed class OriginSettings
{
    public const string SectionName = "Origins";

    /// <summary>
    /// Recognise an origin change in the chat, and read an origin named in a trip request. The session
    /// origin, the unfrozen trip origin and <c>selectedOrg</c> apply whatever this says.
    /// </summary>
    public bool Enabled { get; init; } = true;

    /// <summary>The origin a session starts on when the request carries no valid code.</summary>
    public string DefaultCode { get; init; } = "JFK";

    /// <summary>
    /// <c>CODE=Name;CODE=Name;…</c>, in order: a city with several airports ("New York") is the first
    /// one listed.
    /// </summary>
    public string Airports { get; init; } = string.Empty;

    /// <summary><see cref="Airports"/> split on <c>;</c>, trimmed, blanks dropped, in order; malformed entries are kept for <see cref="Validate"/>.</summary>
    public IReadOnlyList<(string Code, string Name, string Entry)> AirportList =>
        (Airports ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry =>
            {
                var separator = entry.IndexOf('=');
                return separator < 0
                    ? (Code: entry.ToUpperInvariant(), Name: string.Empty, Entry: entry)
                    : (Code: entry[..separator].Trim().ToUpperInvariant(), Name: entry[(separator + 1)..].Trim(), Entry: entry);
            })
            .ToList();

    /// <summary>True when <paramref name="code"/>, trimmed, is exactly three letters A-Z (any case).</summary>
    public static bool IsCode(string? code) =>
        code?.Trim() is { Length: 3 } trimmed && trimmed.All(char.IsAsciiLetter);

    /// <summary>The first problem with these settings, or null when they are valid. A disabled section is not validated.</summary>
    public static string? Validate(OriginSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.Enabled)
        {
            return null;
        }

        var airports = settings.AirportList;

        if (airports.Count == 0)
        {
            return $"{SectionName}:{nameof(Airports)} must name at least one airport.";
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (code, name, entry) in airports)
        {
            if (!entry.Contains('=') || !IsCode(code))
            {
                return $"{SectionName}:{nameof(Airports)} entry '{entry}' must be CODE=Name with a 3-letter code.";
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                return $"{SectionName}:{nameof(Airports)} has a blank name for {code}.";
            }

            if (!seen.Add(code))
            {
                return $"{SectionName}:{nameof(Airports)} lists {code} more than once.";
            }
        }

        if (!IsCode(settings.DefaultCode))
        {
            return $"{SectionName}:{nameof(DefaultCode)} must be a 3-letter code.";
        }

        return null;
    }
}

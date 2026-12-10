using System.Text.RegularExpressions;
using ALG.AI.Agentic.Core;
using MCPClient.API.StateManagement.Chat;
using Microsoft.Extensions.Options;

namespace MCPClient.API.Services.Origin;

/// <summary>A departure airport from the catalogue: its code and display name.</summary>
public sealed record OriginMatch(string Code, string Name);

/// <summary>
/// Spec 0014 section 4.3: the configured departure airports, and what a guest's words name. One origin
/// at a time: a city with several airports ("New York") is the one listed first. Pure after construction.
/// </summary>
public sealed class OriginCatalog
{
    private static readonly Regex StopWords = new(
        @"\b(?:airport|the|intl|international|dc)\b",
        RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    private static readonly Regex Saint = new(
        @"\bsaint\b", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    private static readonly Regex NotAlphanumeric = new(
        @"[^a-z0-9]", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    private static readonly Regex NameParts = new(
        @"\s+-\s+|-|/|,", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["nyc"] = "newyork",
        ["newyorkcity"] = "newyork"
    };

    private readonly Dictionary<string, OriginMatch> _codes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OriginMatch> _names = new(StringComparer.Ordinal);

    // Every airport a name or name part belongs to, in list order ("hawaii" -> five airports).
    private readonly Dictionary<string, List<OriginMatch>> _allNames = new(StringComparer.Ordinal);
    private readonly List<OriginMatch> _listOrder = [];

    public OriginCatalog(IOptions<OriginSettings> options)
        : this(options?.Value ?? throw new ArgumentNullException(nameof(options)))
    {
    }

    public OriginCatalog(OriginSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Enabled = settings.Enabled;
        DefaultCode = OriginSettings.IsCode(settings.DefaultCode) ? settings.DefaultCode.Trim().ToUpperInvariant() : "JFK";

        if (!Enabled)
        {
            return;
        }

        // In list order, and first one wins: a shared city name belongs to the airport listed first.
        foreach (var (code, name, _) in settings.AirportList)
        {
            if (!OriginSettings.IsCode(code) || string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var match = new OriginMatch(code, name);

            if (!_codes.TryAdd(code, match))
            {
                continue;
            }

            _listOrder.Add(match);
            _names.TryAdd(Normalize(name), match);
            AddName(Normalize(name), match);

            foreach (var part in NameParts.Split(name))
            {
                var key = Normalize(part);
                if (key.Length > 0)
                {
                    _names.TryAdd(key, match);
                    AddName(key, match);
                }
            }
        }
    }

    private void AddName(string key, OriginMatch match)
    {
        if (!_allNames.TryGetValue(key, out var matches))
        {
            _allNames[key] = matches = [];
        }

        if (!matches.Contains(match))
        {
            matches.Add(match);
        }
    }

    /// <summary>Recognise origin changes and read origins in trip requests (<c>Origins:Enabled</c>).</summary>
    public bool Enabled { get; }

    /// <summary>The origin a session starts on when the request carries no valid code.</summary>
    public string DefaultCode { get; }

    /// <summary>The catalogue name for <paramref name="code"/>, or null when it is not listed.</summary>
    public string? NameOf(string? code) =>
        code is not null && _codes.TryGetValue(code.Trim().ToUpperInvariant(), out var match) ? match.Name : null;

    /// <summary>"Moline (MLI)" for a listed code, else the code alone ("XYZ").</summary>
    public string Display(string code) =>
        NameOf(code) is { } name ? $"{name} ({code})" : code;

    /// <summary>
    /// The airport <paramref name="text"/> names, or null. A code wins over a name; names match whole
    /// or by part ("Dallas", "O'Hare", "St Louis", "LaGuardia"), ignoring case, punctuation and spacing.
    /// </summary>
    public OriginMatch? Resolve(string? text)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim().TrimEnd('.', '!', '?', ',');

        if (OriginSettings.IsCode(trimmed) && _codes.TryGetValue(trimmed.ToUpperInvariant(), out var byCode))
        {
            return byCode;
        }

        var key = Normalize(trimmed);

        if (Aliases.TryGetValue(key, out var alias))
        {
            key = alias;
        }

        if (key.Length > 0 && _names.TryGetValue(key, out var byName))
        {
            return byName;
        }

        // "San Jose, CA", "Norfolk/Virginia Beach (ORF)": the first part that names a listed airport.
        foreach (var part in NameParts.Split(TrailingCode.Replace(trimmed, string.Empty)))
        {
            var partKey = Normalize(part);
            if (partKey.Length > 0 && partKey != key && _names.TryGetValue(partKey, out var byPart))
            {
                return byPart;
            }
        }

        return null;
    }

    /// <summary>
    /// Every airport <paramref name="text"/> could mean, in list order: one for a code or a name only one
    /// airport has ("Maui"); several for a shared name ("Hawaii", "New York"), so the guest can be asked
    /// which; and, when nothing matches exactly, the airports whose name is within a typo or two
    /// ("Atlnta"). A code is never guessed. Empty when nothing is close.
    /// </summary>
    public IReadOnlyList<OriginMatch> Candidates(string? text)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var trimmed = text.Trim().TrimEnd('.', '!', '?', ',');

        // "Hawaii-Maui (OGG)": the option the guest picked names its code.
        var trailing = TrailingCode.Match(trimmed);
        if (trailing.Success && _codes.TryGetValue(trailing.Value.Trim().Trim('(', ')').ToUpperInvariant(), out var picked))
        {
            return [picked];
        }

        if (OriginSettings.IsCode(trimmed) && _codes.TryGetValue(trimmed.ToUpperInvariant(), out var byCode))
        {
            return [byCode];
        }

        var key = Normalize(trimmed);

        if (Aliases.TryGetValue(key, out var alias))
        {
            key = alias;
        }

        if (key.Length == 0)
        {
            return [];
        }

        if (_allNames.TryGetValue(key, out var byName))
        {
            return byName;
        }

        foreach (var part in NameParts.Split(TrailingCode.Replace(trimmed, string.Empty)))
        {
            var partKey = Normalize(part);
            if (partKey.Length > 0 && partKey != key && _allNames.TryGetValue(partKey, out var byPart))
            {
                return byPart;
            }
        }

        return Close(key);
    }

    // Names within a small edit distance of the key: 1 for a short name, 2 from 8 letters. Only the
    // closest distance counts, so "Houstn" finds both Houston airports and nothing else.
    private IReadOnlyList<OriginMatch> Close(string key)
    {
        if (key.Length < Typos.MinLength)
        {
            return [];
        }

        var allowed = Typos.Allowed(key.Length);
        var best = allowed + 1;
        var found = new List<OriginMatch>();

        foreach (var (name, matches) in _allNames)
        {
            if (name.Length < Typos.MinLength || Math.Abs(name.Length - key.Length) > allowed)
            {
                continue;
            }

            var distance = Typos.Distance(key, name, allowed);

            if (distance < best)
            {
                best = distance;
                found.Clear();
            }

            if (distance == best)
            {
                found.AddRange(matches.Where(match => !found.Contains(match)));
            }
        }

        return best <= allowed ? _listOrder.Where(found.Contains).ToList() : [];
    }

    private static readonly Regex TrailingCode = new(
        @"\s*\([A-Za-z]{3}\)\s*$", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    private static string Normalize(string text)
    {
        var lower = text.ToLowerInvariant().Replace('’', '\'');
        lower = Saint.Replace(lower, "st");
        lower = StopWords.Replace(lower, " ");
        return NotAlphanumeric.Replace(lower, string.Empty);
    }
}

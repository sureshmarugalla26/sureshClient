using System.Globalization;
using System.Text.RegularExpressions;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Services;

/// <summary>
/// A tapped chip answers the question it was offered for. When the offered chips all come from one
/// known list - destinations, themes, amenities, activities, nights, budget bands, months - the
/// picked one is set on its field directly, replacing what was there ("Change theme" then "Adults
/// Only" replaces "beachfront"), instead of hoping the model reads the chip back. Pure.
/// </summary>
public static class PackageChipAnswer
{
    public enum ListKind
    {
        None,
        Destinations,
        Themes,
        Amenities,
        Activities,
        Nights,
        Budget,
        Months
    }

    private static readonly Regex MonthYear = new(@"^(?<month>[A-Za-z]+) (?<year>\d{4})$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Amount = new(@"\$([\d,]+)", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>Applies <paramref name="reply"/> to <paramref name="merged"/> when it is one of the offered chips; returns the list it came from.</summary>
    public static ListKind Apply(string? reply, IReadOnlyList<FollowupOptions>? offered, PackageExtractionResult merged)
    {
        ArgumentNullException.ThrowIfNull(merged);

        var picked = reply?.Trim();
        var options = (offered ?? [])
            .Select(option => option.Question?.Trim())
            .Where(option => !string.IsNullOrEmpty(option))
            .Select(option => option!)
            .ToList();

        if (string.IsNullOrEmpty(picked)
            || !options.Contains(picked, StringComparer.OrdinalIgnoreCase))
        {
            return ListKind.None;
        }

        var kind = KindOf(options);

        switch (kind)
        {
            case ListKind.Destinations:
                merged.DestinationName = Canonical(PackageVocabulary.Destinations, picked);
                merged.DestinationCode = null; // the old destination's code would search the old place
                break;
            case ListKind.Themes:
                merged.HotelThemes = Canonical(PackageVocabulary.HotelThemes, picked);
                break;
            case ListKind.Amenities:
                merged.Amenities = Canonical(PackageVocabulary.Amenities, picked);
                break;
            case ListKind.Activities:
                merged.Activities = Canonical(PackageVocabulary.Activities, picked);
                break;
            case ListKind.Nights:
                merged.Nights = new string(picked.TakeWhile(char.IsDigit).ToArray());
                break;
            case ListKind.Budget:
                ApplyBudget(picked, merged);
                break;
            case ListKind.Months:
                // A picked month replaces exact dates; the length stays.
                merged.Month = MonthYear.Match(picked).Groups["month"].Value;
                merged.DepartureDate = null;
                merged.ReturnDate = null;
                break;
        }

        return kind;
    }

    /// <summary>The one known list every offered chip belongs to, or None when they are mixed or unknown.</summary>
    public static ListKind KindOf(IReadOnlyList<string> options)
    {
        if (options.Count == 0)
        {
            return ListKind.None;
        }

        // Most specific first: "Spa" and "Golf" are both themes and amenities, so the whole set decides.
        if (options.All(IsMonth))
        {
            return ListKind.Months;
        }

        foreach (var (kind, list) in new (ListKind, IReadOnlyList<string>)[]
        {
            (ListKind.Nights, PackageVocabulary.Nights),
            (ListKind.Budget, PackageVocabulary.PriceBands),
            (ListKind.Destinations, PackageVocabulary.Destinations),
            (ListKind.Themes, PackageVocabulary.HotelThemes),
            (ListKind.Amenities, PackageVocabulary.Amenities),
            (ListKind.Activities, PackageVocabulary.Activities)
        })
        {
            if (options.All(option => list.Contains(option, StringComparer.OrdinalIgnoreCase)))
            {
                return kind;
            }
        }

        return ListKind.None;
    }

    private static bool IsMonth(string option)
    {
        var match = MonthYear.Match(option);

        return match.Success
            && DateTime.TryParseExact($"1 {match.Groups["month"].Value} 2000", "d MMMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    // "Under $1,000" -> up to 1000; "$1,000 to $2,000" -> 1000 to 2000; "Over $3,000" -> from 3000.
    // The band replaces the whole range, so the other end is cleared.
    private static void ApplyBudget(string picked, PackageExtractionResult merged)
    {
        var amounts = Amount.Matches(picked)
            .Select(match => match.Groups[1].Value.Replace(",", string.Empty, StringComparison.Ordinal))
            .ToList();

        if (picked.StartsWith("Under", StringComparison.OrdinalIgnoreCase) && amounts.Count == 1)
        {
            merged.MinPrice = null;
            merged.MaximumPrice = amounts[0];
        }
        else if (picked.StartsWith("Over", StringComparison.OrdinalIgnoreCase) && amounts.Count == 1)
        {
            merged.MinPrice = amounts[0];
            merged.MaximumPrice = null;
        }
        else if (amounts.Count == 2)
        {
            merged.MinPrice = amounts[0];
            merged.MaximumPrice = amounts[1];
        }
    }

    private static string Canonical(IReadOnlyList<string> list, string picked) =>
        list.FirstOrDefault(item => string.Equals(item, picked, StringComparison.OrdinalIgnoreCase)) ?? picked;
}

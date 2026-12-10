using System.Globalization;
using System.Text.RegularExpressions;
using MCPClient.API.Models.Chat;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Services;

namespace MCPClient.API.Services.FollowUp;

/// <summary>
/// Results come with a way to narrow them, the way AI shopping sites do it: facets read from the
/// packages actually found, each with how many it leaves, and only those that split the set - a
/// filter every result already matches narrows nothing. Picking one adds that filter. Pure.
/// </summary>
public static class PackageRefinements
{
    public const string Question = "Want to narrow it down?";

    /// <summary>How many refinements are offered.</summary>
    public const int MaxOptions = 4;

    // No counts on the chips: the search returns a capped page (15, in its stored procedure), so
    // "Dining (8)" counted 8 of that page and the Dining search then returned 15. A count from an
    // older chip text, "(8)", is still read.
    private static readonly Regex Rating = new(@"^(?<stars>[1-5]) stars? and up(?: \(\d+\))?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Under = new(@"^under \$(?<amount>[\d,]+)(?: \(\d+\))?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
    private static readonly Regex With = new(@"^with (?<amenity>.+?)(?: \(\d+\))?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Theme = new(@"^(?<theme>.+?)(?: \(\d+\))?$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public enum Kind
    {
        Theme,
        Amenity,
        MinRating,
        MaxPrice
    }

    /// <summary>A picked refinement: which filter, and its value.</summary>
    public sealed record Refinement(Kind Kind, string Value);

    /// <summary>"Great news! I found 15 packages in Punta Cana for Dec 1 to Dec 8, 2026 (7 nights), starting from just $1,005 per person." and the facets.</summary>
    public static (string Answer, string Question, List<FollowupOptions> Options) Build(
        IReadOnlyList<Package> packages, PackageConversationState? state)
    {
        ArgumentNullException.ThrowIfNull(packages);

        var options = Options(packages, state).Select(option => new FollowupOptions { Question = option }).ToList();

        return (Summary(packages, state), options.Count > 0 ? Question : string.Empty, options);
    }

    public static string Summary(IReadOnlyList<Package> packages, PackageConversationState? state)
    {
        var count = packages.Count == 1 ? "1 package" : $"{packages.Count} packages";
        var place = FirstOf(state?.Destination, packages.Select(p => p.DestinationName).FirstOrDefault(), state?.DestinationCode);
        var where = place is null ? string.Empty : $" in {place}";
        var when = When(state);
        var cheapest = Cheapest(packages);
        var from = cheapest > 0 ? $", starting from just {Money(cheapest)} per person" : string.Empty;

        // One upbeat line: the reply opens the results, which are shown in full beneath it.
        return $"Great news! I found {count}{where}{when}{from}.";
    }

    /// <summary>Up to <see cref="MaxOptions"/> facets that split the results, the most even split first.</summary>
    public static IReadOnlyList<string> Options(IReadOnlyList<Package> packages, PackageConversationState? state)
    {
        var total = packages.Count;

        if (total < 2)
        {
            return [];
        }

        var candidates = new List<(string Label, int Count)>();
        var fit = TripFit.For(state);

        // Themes and amenities the results differ on, that are not already filters, and that suit who the
        // trip is for (no "Romance" after "Family").
        candidates.AddRange(Values(packages, p => p.HotelThemes, state?.HotelThemes,
                value => PackageVocabulary.HotelThemes.Contains(value, StringComparer.OrdinalIgnoreCase) && !fit.ExcludesTheme(value))
            .Select(pair => (pair.Value, pair.Count)));
        // Amenities only from the known list: "24-hour front desk" splits results without helping anyone choose.
        candidates.AddRange(Values(packages, p => p.HotelAmenities, state?.Amenities,
                value => PackageVocabulary.Amenities.Contains(value, StringComparer.OrdinalIgnoreCase) && !fit.ExcludesAmenity(value))
            .Select(pair => ($"With {pair.Value}", pair.Count)));

        // Star rating: the best level some, not all, results reach.
        var ratings = packages.Select(p => Stars(p.HotelRating)).ToList();
        foreach (var stars in new[] { 5, 4 })
        {
            var reach = ratings.Count(rating => rating >= stars);
            if (reach > 0 && reach < total)
            {
                candidates.Add(($"{stars} stars and up", reach));
                break;
            }
        }

        // Price: under the middle price, rounded up to a round number, when that splits the set.
        var prices = packages.Select(p => Price(p.PackagePrice)).Where(price => price > 0).OrderBy(price => price).ToList();
        if (prices.Count > 1 && string.IsNullOrWhiteSpace(state?.MaxPrice))
        {
            var cap = Math.Ceiling(prices[prices.Count / 2] / 100m) * 100m;
            var under = prices.Count(price => price < cap);
            if (under > 0 && under < total)
            {
                candidates.Add(($"Under {Money(cap)}", under));
            }
        }

        // What suits the trip first ("With Children's Programs" for a family); then the most even split,
        // which narrows the most usefully; ties keep the order above.
        return candidates
            .Where(candidate => candidate.Count > 0 && candidate.Count < total)
            .Select((candidate, index) => (candidate, index))
            .OrderBy(pair => fit.Prefers(pair.candidate.Label) ? 0 : 1)
            .ThenBy(pair => Math.Abs(pair.candidate.Count * 2 - total))
            .ThenBy(pair => pair.index)
            .Take(MaxOptions)
            .Select(pair => pair.candidate.Label)
            .ToList();
    }

    /// <summary>
    /// The results that meet the filters a facet can set - known themes and amenities, a minimum
    /// rating, a maximum price - since the search does not apply them strictly ("Dining (8)" came back
    /// 15). Free-text filters ("beachfront") are the search's to read. Should narrowing leave nothing,
    /// the search's own results stand rather than a false "nothing found".
    /// </summary>
    public static IReadOnlyList<Package> Narrow(IReadOnlyList<Package> packages, PackageConversationState? state) =>
        Narrow(packages, state, out _);

    /// <inheritdoc cref="Narrow(IReadOnlyList{Package}, PackageConversationState?)"/>
    /// <param name="fellBack">
    /// True only when at least one known filter applied and no package matched, so the unfiltered
    /// results were returned (spec 0007).
    /// </param>
    public static IReadOnlyList<Package> Narrow(IReadOnlyList<Package> packages, PackageConversationState? state, out bool fellBack)
    {
        ArgumentNullException.ThrowIfNull(packages);

        fellBack = false;

        if (state is null || packages.Count == 0)
        {
            return packages;
        }

        var themes = Split(state.HotelThemes).Where(t => PackageVocabulary.HotelThemes.Contains(t, StringComparer.OrdinalIgnoreCase)).ToList();
        var amenities = Split(state.Amenities).Where(a => PackageVocabulary.Amenities.Contains(a, StringComparer.OrdinalIgnoreCase)).ToList();
        var minStars = int.TryParse(state.MinHotelRating, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stars) ? stars : 0;
        var maxPrice = Price(state.MaxPrice);

        var narrowed = packages
            .Where(p => themes.All(theme => Split(p.HotelThemes).Contains(theme, StringComparer.OrdinalIgnoreCase)))
            .Where(p => amenities.All(amenity => Split(p.HotelAmenities).Contains(amenity, StringComparer.OrdinalIgnoreCase)))
            .Where(p => minStars == 0 || Stars(p.HotelRating) >= minStars)
            .Where(p => maxPrice == 0 || Price(p.PackagePrice) is var price && (price == 0 || price < maxPrice))
            .ToList();

        var filtered = themes.Count > 0 || amenities.Count > 0 || minStars != 0 || maxPrice != 0;
        fellBack = filtered && narrowed.Count == 0;

        return narrowed.Count > 0 ? narrowed : packages;
    }

    /// <summary>The refinement an offered option names, or null when the reply is not one.</summary>
    public static Refinement? Recognise(string? reply)
    {
        var text = reply?.Trim() ?? string.Empty;

        if (text.Length == 0)
        {
            return null;
        }

        var rating = Rating.Match(text);
        if (rating.Success)
        {
            return new(Kind.MinRating, rating.Groups["stars"].Value);
        }

        var under = Under.Match(text);
        if (under.Success)
        {
            return new(Kind.MaxPrice, under.Groups["amount"].Value.Replace(",", string.Empty, StringComparison.Ordinal));
        }

        // Themes and amenities only from the known lists, so a destination chip is never read as one.
        var with = With.Match(text);
        if (with.Success && Known(PackageVocabulary.Amenities, with.Groups["amenity"].Value) is { } amenity)
        {
            return new(Kind.Amenity, amenity);
        }

        var theme = Theme.Match(text);

        return theme.Success && Known(PackageVocabulary.HotelThemes, theme.Groups["theme"].Value) is { } known
            ? new(Kind.Theme, known)
            : null;
    }

    /// <summary>Adds the refinement to the search, in both the state and the carried-forward parameters.</summary>
    public static void Apply(Refinement refinement, PackageConversationState state)
    {
        ArgumentNullException.ThrowIfNull(refinement);
        ArgumentNullException.ThrowIfNull(state);

        var parameters = state.PackageParameters ??= new PackageExtractionResult();

        switch (refinement.Kind)
        {
            case Kind.Theme:
                state.HotelThemes = parameters.HotelThemes = Add(state.HotelThemes, refinement.Value);
                break;
            case Kind.Amenity:
                state.Amenities = parameters.Amenities = Add(state.Amenities, refinement.Value);
                break;
            case Kind.MinRating:
                state.MinHotelRating = parameters.MinHotelRating = refinement.Value;
                break;
            case Kind.MaxPrice:
                state.MaxPrice = parameters.MaximumPrice = refinement.Value;
                break;
        }
    }

    // Each distinct comma-separated value, with how many results have it, that some but not all have
    // and that is not already a filter.
    private static IEnumerable<(string Value, int Count)> Values(IReadOnlyList<Package> packages, Func<Package, string?> field, string? applied, Func<string, bool> offerable)
    {
        var already = Split(applied).ToHashSet(StringComparer.OrdinalIgnoreCase);

        return packages
            .SelectMany(package => Split(field(package)).Distinct(StringComparer.OrdinalIgnoreCase))
            .Where(value => !already.Contains(value) && offerable(value))
            .GroupBy(value => value, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Value: group.First(), Count: group.Count()))
            .Where(pair => pair.Count < packages.Count)
            .OrderByDescending(pair => pair.Count)
            .Take(3);
    }

    /// <summary>
    /// Who the trip is for, read from the chosen themes ("family friendly" is the Family theme) and the
    /// travellers: which options would not suit them, and which suit them best. A family is never offered
    /// a couples' option, nor a couple a kids' one; a trip that names both, or neither, is offered everything.
    /// </summary>
    private sealed class TripFit
    {
        private static readonly string[] FamilyThemes = ["Family"];
        private static readonly string[] CoupleThemes = ["Romance", "Adults Only", "Wedding"];

        private static readonly TripFit Family = new(
            excludedThemes: ["Adults Only", "Romance", "Wedding", "Nightlife", "Gaming", "Spa"],
            excludedAmenities: ["Spa", "Massage Services", "Cocktail Lounge"],
            preferred: ["With Children's Programs", "With Children's Play Area", "With Babysitting", "With Game Room"]);

        private static readonly TripFit Couple = new(
            excludedThemes: ["Family"],
            excludedAmenities: ["Children's Programs", "Children's Play Area", "Babysitting", "Game Room"],
            preferred: ["Adults Only", "Romance", "With Spa", "With Massage Services"]);

        private static readonly TripFit Anyone = new([], [], []);

        private readonly HashSet<string> _excludedThemes;
        private readonly HashSet<string> _excludedAmenities;
        private readonly HashSet<string> _preferred;

        private TripFit(string[] excludedThemes, string[] excludedAmenities, string[] preferred)
        {
            _excludedThemes = new(excludedThemes, StringComparer.OrdinalIgnoreCase);
            _excludedAmenities = new(excludedAmenities, StringComparer.OrdinalIgnoreCase);
            _preferred = new(preferred, StringComparer.OrdinalIgnoreCase);
        }

        public static TripFit For(PackageConversationState? state)
        {
            var themes = Split(state?.HotelThemes).ToList();
            var family = state?.Party == Party.Family || themes.Any(t => FamilyThemes.Contains(t, StringComparer.OrdinalIgnoreCase));
            var couple = state?.Party == Party.Couple || themes.Any(t => CoupleThemes.Contains(t, StringComparer.OrdinalIgnoreCase));

            return (family, couple) switch
            {
                (true, false) => Family,
                (false, true) => Couple,
                _ => Anyone
            };
        }

        public bool ExcludesTheme(string theme) => _excludedThemes.Contains(theme);

        public bool ExcludesAmenity(string amenity) => _excludedAmenities.Contains(amenity);

        public bool Prefers(string label) => _preferred.Contains(label);
    }

    private static IEnumerable<string> Split(string? values) =>
        (values ?? string.Empty)
            .Split([',', '|', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(value => value.Length is > 1 and <= 30 && !value.Contains(" - ", StringComparison.Ordinal));

    private static string? Known(IReadOnlyList<string> list, string value) =>
        list.FirstOrDefault(item => string.Equals(item, value.Trim(), StringComparison.OrdinalIgnoreCase));

    private static string Add(string? existing, string value) =>
        string.IsNullOrWhiteSpace(existing) ? value
            : Split(existing).Contains(value, StringComparer.OrdinalIgnoreCase) ? existing
            : $"{existing}, {value}";

    private static int Stars(string? rating) =>
        decimal.TryParse(new string((rating ?? string.Empty).TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()), NumberStyles.Number, CultureInfo.InvariantCulture, out var stars)
            ? (int)Math.Floor(stars)
            : 0;

    /// <summary>A package or budget price as a number; 0 when it is not one.</summary>
    internal static decimal Price(string? price) =>
        decimal.TryParse(price, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ? amount : 0;

    /// <summary>The cheapest positive price of the packages, as the summary quotes it; 0 when there is none.</summary>
    internal static decimal Cheapest(IReadOnlyList<Package> packages) =>
        packages.Select(p => Price(p.PackagePrice)).Where(price => price > 0).DefaultIfEmpty(0).Min();

    internal static string Money(decimal amount) => amount.ToString("$#,0", CultureInfo.InvariantCulture);

    private static string? FirstOf(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    // " for Dec 1 to Dec 8, 2026 (7 nights)", " in December", or "".
    private static string When(PackageConversationState? state)
    {
        if (state is null)
        {
            return string.Empty;
        }

        var departure = PackageTripDates.TryParseDate(state.DepartureDate);
        var returnDate = PackageTripDates.TryParseDate(state.ReturnDate);
        var nights = string.IsNullOrWhiteSpace(state.Nights) ? string.Empty : $" ({state.Nights.Trim()} nights)";

        if (departure is not null && returnDate is not null)
        {
            return $" for {departure.Value.ToString("MMM d", CultureInfo.InvariantCulture)} to {returnDate.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}{nights}";
        }

        return string.IsNullOrWhiteSpace(state.Month) ? string.Empty : $" in {state.Month.Trim()}{nights}";
    }
}

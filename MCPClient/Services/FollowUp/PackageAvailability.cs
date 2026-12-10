using System.Globalization;
using System.Text.RegularExpressions;
using ALG.AI.Agentic.Core;
using MCPClient.API.Models.Chat;
using MCPClient.API.StateManagement.Services;

namespace MCPClient.API.Services.FollowUp;

/// <summary>
/// When a package search finds nothing, what nearby IS available: the same destination in the same
/// month without the exact dates and length, then also without the filters. Each departure offered
/// is one a package was found for, so picking it finds packages. Pure; the caller runs the searches.
/// </summary>
public static class PackageAvailability
{
    /// <summary>How many departures are offered as options.</summary>
    public const int MaxOptions = 3;

    private static readonly Regex TryDates = new(
        @"^try (?<from>[a-z]{3} \d{1,2}) to (?<to>[a-z]{3} \d{1,2}, \d{4}) \((?<nights>\d{1,2}) nights?\)(?<nofilters> without filters)?$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        TimeSpan.FromMilliseconds(100));

    /// <summary>One relaxed search to run, and whether it dropped the filters.</summary>
    public sealed record Relaxed(ChatInputs Inputs, bool WithoutFilters);

    /// <summary>What a relaxed search found, ready to show.</summary>
    /// <param name="Packages">The bookable packages found, shown as the reply's cards: a reply that says
    /// "Antigua has 9 packages" shows them.</param>
    /// <param name="Note">The banner over the alternatives: what was relaxed to find them.</param>
    public sealed record Found(string Sentence, IReadOnlyList<string> Options, IReadOnlyList<Package> Packages, string Note);

    /// <summary>A picked departure: the exact dates to search, and whether to drop the filters.</summary>
    public sealed record PickedDeparture(string DepartureDate, string ReturnDate, bool WithoutFilters);

    /// <summary>
    /// The relaxed searches, in order. None when the search named no destination or no time at all:
    /// "anything, any time" is not a nearby alternative.
    /// </summary>
    public static IReadOnlyList<Relaxed> Searches(ChatInputs searched, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(searched);

        var month = MonthOf(searched);

        if (month is null || (string.IsNullOrWhiteSpace(searched.DestinationCode) && string.IsNullOrWhiteSpace(searched.Destination)))
        {
            return [];
        }

        var sameMonth = Copy(searched);
        sameMonth.Month = month;
        sameMonth.DepartureDate = null;
        sameMonth.ReturnDate = null;
        sameMonth.Nights = null;

        // The month's next occurrence: its name alone also matches last year's departures.
        var window = MCPClient.API.StateManagement.Chat.PackageVocabulary.MonthWindow(month, today);
        sameMonth.CalStartDate = window?.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        sameMonth.CalEndDate = window?.End.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var searches = new List<Relaxed>();

        // Already a month-only search with no length: the first relaxation would repeat it.
        if (!string.IsNullOrWhiteSpace(searched.DepartureDate) || !string.IsNullOrWhiteSpace(searched.Nights))
        {
            searches.Add(new(sameMonth, false));
        }

        if (HasFilters(searched))
        {
            var noFilters = Copy(sameMonth);
            noFilters.HotelThemes = noFilters.Amenities = noFilters.Activities = noFilters.HotelName = null;
            noFilters.MinPrice = noFilters.MaxPrice = noFilters.MinHotelRating = noFilters.MaxHotelRating = null;
            searches.Add(new(noFilters, true));
        }

        return searches;
    }

    /// <summary>
    /// "Aruba has 8 packages in December, 4 to 7 nights, from $777 per person." and the departures
    /// nearest the one asked for. Null when nothing usable was found.
    /// </summary>
    /// <param name="today">Departures before tomorrow are never offered: a month-only search can return
    /// last year's inventory ("Dec 1 to Dec 4, 2025" was offered in October 2026).</param>
    public static Found? Describe(IReadOnlyList<Package> packages, ChatInputs searched, bool withoutFilters, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(packages);
        ArgumentNullException.ThrowIfNull(searched);

        var bookable = packages
            .Where(package => Trip(package) is { } trip && trip.Departure > today)
            .ToList();

        var trips = bookable
            .Select(package => Trip(package)!.Value)
            .ToList();

        if (trips.Count == 0)
        {
            return null;
        }

        var place = FirstOf(searched.Destination, packages.Select(p => p.DestinationName).FirstOrDefault(), searched.DestinationCode) ?? "There";
        var month = MonthOf(searched) ?? trips[0].Departure.ToString("MMMM", CultureInfo.InvariantCulture);
        var low = trips.Min(trip => trip.Nights);
        var high = trips.Max(trip => trip.Nights);
        var length = low == high ? $"{low} nights" : $"{low} to {high} nights";
        var cheapest = trips.Where(trip => trip.Price > 0).Select(trip => trip.Price).DefaultIfEmpty(0).Min();
        var price = cheapest > 0 ? $", from {cheapest.ToString("$#,0", CultureInfo.InvariantCulture)} per person" : string.Empty;
        var filters = withoutFilters ? " without your filters" : string.Empty;
        var count = trips.Count == 1 ? "1 package" : $"{trips.Count} packages";

        var sentence = $"{place} has {count} in {month}{filters}, {length}{price}.";

        // Distinct departures, nearest the date asked for first (else the earliest).
        var wanted = PackageTripDates.TryParseDate(searched.DepartureDate);
        var options = trips
            .GroupBy(trip => (trip.Departure, trip.Return))
            .Select(group => group.First())
            .OrderBy(trip => wanted is null ? trip.Departure.DayNumber : Math.Abs(trip.Departure.DayNumber - wanted.Value.DayNumber))
            .ThenBy(trip => trip.Departure)
            .Take(MaxOptions)
            .Select(trip => Option(trip.Departure, trip.Return, trip.Nights, withoutFilters))
            .ToList();

        // Each alternative says what it is: its own dates and length, against the search.
        foreach (var package in bookable)
        {
            var trip = Trip(package)!.Value;
            package.MatchNote = $"Alternative · {trip.Departure.ToString("MMM d", CultureInfo.InvariantCulture)} to "
                + $"{trip.Return.ToString("MMM d", CultureInfo.InvariantCulture)} · {trip.Nights} {(trip.Nights == 1 ? "night" : "nights")}";
        }

        var relaxed = withoutFilters && FilterNames(searched) is { Count: > 0 } names
            ? $"without your filters: {string.Join(", ", names)}"
            : $"other dates and lengths in {month}";

        return new(sentence, options, bookable, $"Closest matches · {relaxed}");
    }

    /// <summary>
    /// The packages that have not left yet: departing after today. One whose date cannot be read is
    /// kept - unknown is not past.
    /// </summary>
    public static IReadOnlyList<Package> Upcoming(IReadOnlyList<Package> packages, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(packages);

        return packages
            .Where(package => PackageTripDates.TryParseDate(package.DepartureDate) is not { } departure || departure > today)
            .ToList();
    }

    /// <summary>The departure an offered option names, or null when the reply is not one.</summary>
    public static PickedDeparture? Recognise(string? reply)
    {
        var match = TryDates.Match(reply?.Trim() ?? string.Empty);

        if (!match.Success)
        {
            return null;
        }

        var returnDate = DateOnly.TryParseExact(match.Groups["to"].Value, "MMM d, yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to) ? to : (DateOnly?)null;
        var departure = returnDate is null
            ? null
            : DepartureBefore(match.Groups["from"].Value, returnDate.Value);

        return departure is null
            ? null
            : new(
                departure.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                returnDate!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                match.Groups["nofilters"].Success);
    }

    // "Try Dec 5 to Dec 9, 2026 (4 nights)". "to", never a spaced dash: the front end splits a
    // label on " - " into a headline and a subtitle.
    public static string Option(DateOnly departure, DateOnly returnDate, int nights, bool withoutFilters) =>
        $"Try {departure.ToString("MMM d", CultureInfo.InvariantCulture)} to {returnDate.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)} "
        + $"({nights} {(nights == 1 ? "night" : "nights")}){(withoutFilters ? " without filters" : string.Empty)}";

    // The departure's year is the return's, or the one before when the stay crosses the new year.
    private static DateOnly? DepartureBefore(string monthDay, DateOnly returnDate)
    {
        foreach (var year in new[] { returnDate.Year, returnDate.Year - 1 })
        {
            if (DateOnly.TryParseExact($"{monthDay}, {year}", "MMM d, yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var departure)
                && departure < returnDate)
            {
                return departure;
            }
        }

        return null;
    }

    private static (DateOnly Departure, DateOnly Return, int Nights, decimal Price)? Trip(Package package)
    {
        var departure = PackageTripDates.TryParseDate(package.DepartureDate);
        var returnDate = PackageTripDates.TryParseDate(package.ReturnDate);

        if (departure is null || returnDate is null || returnDate <= departure)
        {
            return null;
        }

        var nights = int.TryParse(package.Nights, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stated) && stated > 0
            ? stated
            : returnDate.Value.DayNumber - departure.Value.DayNumber;
        var price = decimal.TryParse(package.PackagePrice, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ? amount : 0;

        return (departure.Value, returnDate.Value, nights, price);
    }

    // The month the search was about: its own, else the departure's.
    private static string? MonthOf(ChatInputs searched)
    {
        if (!string.IsNullOrWhiteSpace(searched.Month))
        {
            return searched.Month.Trim();
        }

        var departure = PackageTripDates.TryParseDate(searched.DepartureDate);

        return departure?.ToString("MMMM", CultureInfo.InvariantCulture);
    }

    // The search's filters as the guest named them: "kids clubs", "4 stars and up", "up to $2,000".
    private static IReadOnlyList<string> FilterNames(ChatInputs inputs)
    {
        var names = new List<string>();

        foreach (var value in new[] { inputs.HotelThemes, inputs.Amenities, inputs.Activities, inputs.HotelName })
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                names.Add(value.Trim());
            }
        }

        if (!string.IsNullOrWhiteSpace(inputs.MinHotelRating))
        {
            names.Add($"{inputs.MinHotelRating.Trim()} stars and up");
        }

        var min = decimal.TryParse(inputs.MinPrice, NumberStyles.Number, CultureInfo.InvariantCulture, out var low) && low > 0 ? low : (decimal?)null;
        var max = decimal.TryParse(inputs.MaxPrice, NumberStyles.Number, CultureInfo.InvariantCulture, out var high) && high > 0 ? high : (decimal?)null;

        if (min is not null || max is not null)
        {
            names.Add((min, max) switch
            {
                (not null, not null) => $"{min.Value.ToString("$#,0", CultureInfo.InvariantCulture)} to {max.Value.ToString("$#,0", CultureInfo.InvariantCulture)}",
                (null, not null) => $"up to {max!.Value.ToString("$#,0", CultureInfo.InvariantCulture)}",
                _ => $"from {min!.Value.ToString("$#,0", CultureInfo.InvariantCulture)}"
            });
        }

        return names;
    }

    private static bool HasFilters(ChatInputs inputs) =>
        new[]
        {
            inputs.HotelThemes, inputs.Amenities, inputs.Activities, inputs.HotelName,
            inputs.MinPrice, inputs.MaxPrice, inputs.MinHotelRating, inputs.MaxHotelRating
        }.Any(value => !string.IsNullOrWhiteSpace(value));

    private static string? FirstOf(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    private static ChatInputs Copy(ChatInputs inputs) =>
        System.Text.Json.JsonSerializer.Deserialize<ChatInputs>(System.Text.Json.JsonSerializer.Serialize(inputs))!;
}

namespace MCPClient.API.StateManagement.Chat;

/// <summary>
/// The package values the assistant offers: one copy, read by call C's prompt and by the controls
/// the front end asks for by code (see <c>PackageControlRequest</c>).
/// </summary>
public static class PackageVocabulary
{
    /// <summary>
    /// The sold destinations: exactly the business list (Mexico: Cancun and Riviera Maya, Cozumel, Puerto
    /// Vallarta - Riviera Nayarit, Los Cabos; Caribbean: the other ten). Any other place is not offered
    /// (see <see cref="SupportedDestinations"/>).
    /// </summary>
    public static readonly IReadOnlyList<string> Destinations =
    [
        "Antigua", "Aruba", "Cancun", "Curacao", "Cozumel", "Jamaica - Montego Bay", "Nassau & Paradise Island",
        "Turks and Caicos", "Dominican Republic - Puerto Plata", "Dominican Republic - Punta Cana",
        "Puerto Vallarta & Riviera Nayarit", "Los Cabos", "Puerto Rico - San Juan", "St. Martin / St. Maarten"
    ];

    /// <summary>The destination codes of <see cref="Destinations"/>.</summary>
    public static readonly IReadOnlyList<string> DestinationCodes =
        ["ANU", "AUA", "CUN", "CUR", "CZM", "MBJ", "NAS", "PLS", "POP", "PUJ", "PVR", "SJD", "SJU", "SXM"];

    /// <summary>
    /// The trending destinations offered first when a guest types "change my destination", in order.
    /// Each is a <see cref="Destinations"/> name exactly, so a pick is read like any destination chip.
    /// </summary>
    public static readonly IReadOnlyList<string> TrendingDestinations =
    [
        "Puerto Rico - San Juan", "Los Cabos", "Puerto Vallarta & Riviera Nayarit", "Dominican Republic - Punta Cana",
        "Nassau & Paradise Island", "Jamaica - Montego Bay", "Cozumel", "Cancun", "Aruba"
    ];

    public static readonly IReadOnlyList<string> HotelThemes =
    [
        "All-Inclusive", "Adults Only", "Family", "Luxury", "Romance", "Wedding", "Golf", "Culture", "On the Beach",
        "Spa", "Nightlife", "Dining", "Diving", "Snorkeling", "Shopping", "Gaming", "Mystery Deal"
    ];

    public static readonly IReadOnlyList<string> Activities =
    [
        "Sightseeing Tours", "Beach", "Snorkeling/Scuba", "Water Sports", "Sailing", "Golf", "Shopping", "Wine Tasting",
        "Nightlife", "Spa", "Children's Activities", "Nature", "Theatre", "Surfing/Wind Sailing", "Gambling", "Hiking",
        "Biking", "Climbing", "Miniature Golf", "Safari/Wilderness", "Horseback Riding", "Rafting", "Pool", "Skydiving",
        "Sports/Gym"
    ];

    public static readonly IReadOnlyList<string> Amenities =
    [
        "Airport Shuttle", "Spa", "Outdoor Pool", "Restaurant", "Cocktail Lounge", "Golf", "Live Entertainment",
        "Poolside Service", "Area Transportation Service", "Massage Services", "Beachfront", "Indoor Pool",
        "Wheelchair Accessible", "Pets Allowed", "Boutiques/Stores", "Children's Programs", "Babysitting",
        "Children's Play Area", "Exercise Gym", "Game Room", "Pool", "Dry Cleaning", "Meal Plan", "Room Service",
        "Tour/Sightseeing Desk", "Breakfast Options", "Currency Exchange", "Beach", "Biking"
    ];

    /// <summary>
    /// Three bookable months as "October 2026": this month while at least a week of it is left (the
    /// calendar books from tomorrow), otherwise starting next month. Never a past month - the model
    /// writing these did not know today's date and offered "Travel in September" in October.
    /// </summary>
    public static IReadOnlyList<string> MonthQuickPicks(DateOnly today)
    {
        var daysLeft = DateTime.DaysInMonth(today.Year, today.Month) - today.Day;
        var first = new DateOnly(today.Year, today.Month, 1).AddMonths(daysLeft >= 7 ? 0 : 1);

        return Enumerable.Range(0, 3)
            .Select(offset => first.AddMonths(offset).ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
    }

    /// <summary>
    /// The next bookable occurrence of a month, as a departure window: from tomorrow when it is this
    /// month, next year's when it has passed. Null when the text names no month.
    /// </summary>
    public static (DateOnly Start, DateOnly End)? MonthWindow(string? month, DateOnly today)
    {
        var name = month?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

        if (name is null
            || !DateTime.TryParseExact($"1 {name} 2000", ["d MMMM yyyy", "d MMM yyyy"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed))
        {
            return null;
        }

        var year = parsed.Month < today.Month ? today.Year + 1 : today.Year;
        var first = new DateOnly(year, parsed.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var tomorrow = today.AddDays(1);

        if (last < tomorrow)
        {
            // The last day of this month is today: its next occurrence is next year.
            first = first.AddYears(1);
            last = first.AddMonths(1).AddDays(-1);
        }

        return (first < tomorrow ? tomorrow : first, last);
    }

    public static readonly IReadOnlyList<string> Nights = ["3 Nights", "4 Nights", "5 Nights", "6 Nights", "7 Nights"];

    /// <summary>Per-person budget bands; each reads as a price the extraction understands.</summary>
    public static readonly IReadOnlyList<string> PriceBands =
        ["Under $1,000", "$1,000 to $2,000", "$2,000 to $3,000", "Over $3,000"];
}

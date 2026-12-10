using System.Globalization;
using MCPClient.API.Models.Chat;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Services;

namespace MCPClient.API.Services.Advisor;

/// <summary>
/// What the advisor is given (spec 0007 section 4.7): data only - the trip, the party, the summary
/// line and the first <see cref="MaxFacts"/> shown packages. The names and prices the reply may
/// quote follow from it, and are what <see cref="PackageAdvisorChecks"/> checks the reply against.
/// </summary>
public sealed record AdvisorInput(
    string? Destination,
    string? When,
    string? Nights,
    string? Budget,
    string? Themes,
    string? Party,
    bool FellBack,
    string Summary,
    IReadOnlyList<AdvisorPackageFact> Packages,
    string? CheapestPrice,
    IReadOnlyList<string> UnshownHotelNames,
    IReadOnlyList<string> BudgetPrices)
{
    public const int MaxFacts = 6;
    public const int MaxAmenities = 5;

    /// <summary>
    /// The whole-dollar prices the reply may quote anywhere: the facts' and the summary's cheapest. The
    /// guest's budget (<see cref="BudgetPrices"/>) may be quoted only as a budget (<see cref="PackageAdvisorChecks"/>).
    /// </summary>
    public IReadOnlySet<string> AllowedPrices =>
        Packages.Select(p => p.PricePerPerson)
            .Append(CheapestPrice)
            .Where(price => !string.IsNullOrEmpty(price))
            .Select(price => price!)
            .ToHashSet(StringComparer.Ordinal);

    public static AdvisorInput From(
        IReadOnlyList<Package> packages, PackageConversationState? state, bool fellBack, string summary)
    {
        ArgumentNullException.ThrowIfNull(packages);

        var shown = packages.Take(MaxFacts).ToList();
        var given = shown.SelectMany(Names).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // An unshown name inside a shown one ("Riu Palace" in "Riu Palace Peninsula") is never flagged:
        // naming the shown resort would name it too.
        var beyond = packages.Skip(MaxFacts)
            .SelectMany(Names)
            .Where(name => !given.Any(shownName => shownName.Contains(name, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var cheapest = PackageRefinements.Cheapest(packages);
        var budget = new[] { state?.MinPrice, state?.MaxPrice }
            .Select(PackageRefinements.Price)
            .Where(amount => amount > 0)
            .Select(PackageRefinements.Money)
            .ToList();

        return new AdvisorInput(
            FirstOf(state?.Destination, packages.Select(p => p.DestinationName).FirstOrDefault(), state?.DestinationCode),
            WhenOf(state),
            FirstOf(state?.Nights),
            BudgetOf(state),
            FirstOf(state?.HotelThemes),
            PackageParty.Describe(state?.Party, state?.Occasion),
            fellBack,
            summary,
            shown.Select(Fact).ToList(),
            cheapest > 0 ? PackageRefinements.Money(cheapest) : null,
            beyond,
            budget);
    }

    // The hotel name is OnlyHotelName, else HotelName; the check reads both.
    private static IEnumerable<string> Names(Package package) =>
        new[] { package.OnlyHotelName, package.HotelName }
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!.Trim());

    private static AdvisorPackageFact Fact(Package package)
    {
        var price = PackageRefinements.Price(package.PackagePrice);

        return new AdvisorPackageFact(
            FirstOf(package.OnlyHotelName, package.HotelName),
            price > 0 ? PackageRefinements.Money(price) : null,
            FirstOf(package.Nights),
            FirstOf(package.DepartureDate),
            FirstOf(package.HotelRating),
            FirstOf(package.HotelThemes),
            (package.HotelAmenities ?? string.Empty)
                .Split([',', '|', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Take(MaxAmenities)
                .ToList());
    }

    // In the same whole-dollar form the reply may quote it in: "up to $1,500 per person".
    private static string? BudgetOf(PackageConversationState? state)
    {
        var min = PackageRefinements.Price(state?.MinPrice);
        var max = PackageRefinements.Price(state?.MaxPrice);

        if (min > 0 && max > 0)
        {
            return $"{PackageRefinements.Money(min)} to {PackageRefinements.Money(max)} per person";
        }

        if (max > 0)
        {
            return $"up to {PackageRefinements.Money(max)} per person";
        }

        return min > 0 ? $"from {PackageRefinements.Money(min)} per person" : null;
    }

    private static string? WhenOf(PackageConversationState? state)
    {
        var departure = PackageTripDates.TryParseDate(state?.DepartureDate);
        var returnDate = PackageTripDates.TryParseDate(state?.ReturnDate);

        return departure is not null && returnDate is not null
            ? $"{departure.Value.ToString("MMM d", CultureInfo.InvariantCulture)} to {returnDate.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}"
            : FirstOf(state?.Month);
    }

    private static string? FirstOf(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();
}

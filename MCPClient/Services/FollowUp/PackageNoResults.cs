using System.Globalization;
using System.Text.RegularExpressions;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Services;

namespace MCPClient.API.Services.FollowUp;

/// <summary>
/// A package search that found nothing is not a dead end: say what was searched, show the filters
/// that were applied, and let each one be changed with its own control. The same list answers the
/// front end's "Change Preferences". Every option is acted on exactly by the next turn. Pure.
/// </summary>
public static class PackageNoResults
{
    public const string SearchWithoutFilters = "Search without filters";

    /// <summary>The front end's own chip (and typed request) to change the search.</summary>
    public const string ChangePreferences = "Change Preferences";

    public const string Question = "Want to change one of these?";
    public const string ChangeQuestion = "Here's what I searched with. What would you like to change?";
    public const string OpenQuestion = "Tell me what you'd like to change and I'll search again.";

    private const int MinNights = 3;

    private static readonly Regex ShorterStay = new(
        @"^try a (\d{1,2})-night stay$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        TimeSpan.FromMilliseconds(100));

    // "Change dates (Oct 22 to Oct 29, 2026)" -> "dates"
    private static readonly Regex ChangeFilter = new(
        @"^change (destination|dates|nights|budget|theme|amenities|activities)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        TimeSpan.FromMilliseconds(100));

    public enum Command
    {
        None,
        ChangeFilter,
        SearchWithoutFilters,
        ChangePreferences,
        ShorterStay
    }

    /// <summary>One applied filter: what it is called, its current value, and the control that changes it.</summary>
    public sealed record AppliedFilter(string Name, string Value, string ControlCd)
    {
        public string Option => $"Change {Name} ({Value})";
    }

    public const string AvailableQuestion = "Want to try one of these?";

    /// <param name="available">What a relaxed search found nearby; its departures are offered first.</param>
    public static (string Answer, string Question, List<FollowupOptions> Options) Build(
        PackageConversationState? state, PackageAvailability.Found? available = null)
    {
        var options = ToFollowupOptions((available?.Options ?? []).Concat(Options(state)));
        var answer = available is null
            ? $"I couldn't find any packages {Describe(state)}. Availability changes often, so a small change usually helps."
            : $"I couldn't find any packages {Describe(state)}, but {LowerFirst(available.Sentence)}"
              + (available.Packages.Count > 0 ? " Here they are." : string.Empty);

        return (
            answer,
            available is not null ? AvailableQuestion : options.Count > 0 ? Question : OpenQuestion,
            options);
    }

    // "Aruba has…" stays capitalised; only a sentence starting with a common word is lowered.
    private static string LowerFirst(string sentence) =>
        sentence.StartsWith("There ", StringComparison.Ordinal) ? "t" + sentence[1..] : sentence;

    /// <summary>The answer to "Change Preferences": the applied filters, each changeable.</summary>
    public static (string Question, IReadOnlyList<string> Options) ForChangePreferences(PackageConversationState? state)
    {
        var options = Options(state);

        return (options.Count > 0 ? ChangeQuestion : OpenQuestion, options);
    }

    /// <summary>
    /// What the reply asks for. An option counts only when it was offered last turn, so ordinary text
    /// is never taken as a command; the front end's "Change Preferences" counts after any package turn.
    /// </summary>
    public static (Command Command, string? ControlCd, int? Nights) Recognise(string? userPrompt, IReadOnlyList<FollowupOptions>? offered)
    {
        var reply = userPrompt?.Trim();

        if (string.IsNullOrEmpty(reply))
        {
            return (Command.None, null, null);
        }

        if (string.Equals(reply, ChangePreferences, StringComparison.OrdinalIgnoreCase))
        {
            return (Command.ChangePreferences, null, null);
        }

        // "Change nights (7)" is this server's own wording, so it is read even when the chips it came
        // with were lost (session state is in memory; a restart dropped it mid-conversation).
        var ownChange = ChangeFilter.Match(reply);

        if (ownChange.Success && reply.EndsWith(')'))
        {
            return (Command.ChangeFilter, ControlFor(ownChange.Groups[1].Value), null);
        }

        // A typed "change my preferences" / "change the theme" asks for the same options the chips do.
        var generic = GenericChange(reply);

        if (generic is not null)
        {
            return generic.Length == 0
                ? (Command.ChangePreferences, null, null)
                : (Command.ChangeFilter, ControlFor(generic), null);
        }

        if (!(offered ?? []).Any(option => string.Equals(option.Question?.Trim(), reply, StringComparison.OrdinalIgnoreCase)))
        {
            return (Command.None, null, null);
        }

        if (string.Equals(reply, SearchWithoutFilters, StringComparison.OrdinalIgnoreCase))
        {
            return (Command.SearchWithoutFilters, null, null);
        }

        var change = ChangeFilter.Match(reply);

        if (change.Success)
        {
            return (Command.ChangeFilter, ControlFor(change.Groups[1].Value), null);
        }

        var stay = ShorterStay.Match(reply);

        return stay.Success
            ? (Command.ShorterStay, null, int.Parse(stay.Groups[1].Value, CultureInfo.InvariantCulture))
            : (Command.None, null, null);
    }

    /// <summary>
    /// True for this server's own chip wording - "Change Preferences", "Change nights (7)" - which
    /// always belongs to the package flow, whatever the intent model makes of it.
    /// </summary>
    public static bool IsOwnCommand(string? reply) =>
        Recognise(reply, null).Command is Command.ChangePreferences or Command.ChangeFilter
        && (string.Equals(reply?.Trim(), ChangePreferences, StringComparison.OrdinalIgnoreCase) || !IsChangeRequest(reply));

    /// <summary>
    /// True for a typed request to change the search with no new value in it - "change my preferences",
    /// "I want to change the theme" - which asks for the options, not a new search. Unlike
    /// <see cref="IsOwnCommand"/> it only means this with a trip to change.
    /// </summary>
    public static bool IsChangeRequest(string? reply) => GenericChange(reply) is not null;

    // "change my preferences" -> "preferences", "can I change the travel dates?" -> "travel dates".
    // The whole message must be the request: "change theme to beach" carries a value and is left to the model.
    private static readonly Regex GenericChangeRequest = new(
        @"^(?:please\s+|pls\s+)?"
        + @"(?:(?:i|we)(?:'d|\s+would)?\s+(?:like|want|need)\s+to\s+|i\s+wanna\s+|(?:can|could|may)\s+(?:i|we|you)\s+|let\s+me\s+|let's\s+|help\s+me\s+)?"
        + @"(?:change|update|modify|edit|adjust|tweak|refine)\s+"
        + @"(?:(?:my|the|our|these|those|some)\s+)?"
        + @"(?:(?:search|travel|trip|package|hotel)\s+)?"
        + @"(preferences?|filters?|search|options|selections?|destination|dates?|nights|number\s+of\s+nights|budget|price|themes?|amenities|activities)"
        + @"(?:\s+(?:preferences?|filters?))?"
        + @"(?:\s+please)?\s*[?.!]*$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        TimeSpan.FromMilliseconds(100));

    // The filter named by a generic request ("theme", "travel dates"), "" for the whole search, or null.
    private static string? GenericChange(string? reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
        {
            return null;
        }

        try
        {
            var match = GenericChangeRequest.Match(reply.Trim());

            if (!match.Success)
            {
                return null;
            }

            var name = Regex.Replace(match.Groups[1].Value.ToLowerInvariant(), @"\s+", " ");

            return name switch
            {
                "preference" or "preferences" or "filter" or "filters" or "search" or "options" or "selection" or "selections" => string.Empty,
                "date" => "dates",
                "number of nights" => "nights",
                "price" => "budget",
                "themes" => "theme",
                _ => name
            };
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary>Clears what the command lets go of, in both the state and the carried-forward parameters.</summary>
    public static void Apply(Command command, PackageConversationState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (command != Command.SearchWithoutFilters)
        {
            // A changed filter is replaced by the value picked next, never cleared before it.
            return;
        }

        var parameters = state.PackageParameters ??= new PackageExtractionResult();

        state.HotelThemes = state.Amenities = state.Activities = state.HotelName = null;
        state.MinPrice = state.MaxPrice = state.MinHotelRating = state.MaxHotelRating = null;
        parameters.HotelThemes = parameters.Amenities = parameters.Activities = parameters.HotelName = null;
        parameters.MinPrice = parameters.MaximumPrice = parameters.MinHotelRating = parameters.MaxHotelRating = null;
    }

    /// <summary>The applied filters, each changeable, then the shorter stay and the no-filter search where they apply.</summary>
    public static IReadOnlyList<string> Options(PackageConversationState? state)
    {
        if (state is null)
        {
            return [];
        }

        var options = AppliedFilters(state).Select(filter => filter.Option).ToList();

        if (int.TryParse(state.Nights, NumberStyles.None, CultureInfo.InvariantCulture, out var nights) && nights > MinNights)
        {
            options.Add($"Try a {Math.Max(MinNights, nights - 2)}-night stay");
        }

        if (HasFilters(state))
        {
            options.Add(SearchWithoutFilters);
        }

        return options;
    }

    public static IReadOnlyList<AppliedFilter> AppliedFilters(PackageConversationState? state)
    {
        var filters = new List<AppliedFilter>();

        if (state is null)
        {
            return filters;
        }

        var destination = FirstOf(state.Destination, state.DestinationCode);

        if (destination is not null)
        {
            filters.Add(new("destination", destination, FollowUpComponentCodes.Destinations));
        }

        var dates = DatesText(state);
        var nights = string.IsNullOrWhiteSpace(state.Nights) ? null : state.Nights.Trim();

        // An exact range already fixes the length, so it is one choice, not two: changing the dates
        // changes the nights. A month or a start date alone leaves the length its own filter.
        var isRange = PackageTripDates.TryParseDate(state.DepartureDate) is not null
            && PackageTripDates.TryParseDate(state.ReturnDate) is not null;

        if (dates is not null)
        {
            var value = isRange && nights is not null ? $"{dates} · {NightsText(nights)}" : dates;
            filters.Add(new("dates", value, FollowUpComponentCodes.TravelDates));
        }

        if (nights is not null && !(isRange && dates is not null))
        {
            filters.Add(new("nights", nights, FollowUpComponentCodes.Nights));
        }

        var budget = BudgetText(state.MinPrice, state.MaxPrice);

        if (budget is not null)
        {
            filters.Add(new("budget", budget, FollowUpComponentCodes.Price));
        }

        AddIfSet(filters, "theme", state.HotelThemes, FollowUpComponentCodes.Themes);
        AddIfSet(filters, "amenities", state.Amenities, FollowUpComponentCodes.Amenities);
        AddIfSet(filters, "activities", state.Activities, FollowUpComponentCodes.Activities);

        return filters;
    }

    private static string ControlFor(string name) => name.ToLowerInvariant() switch
    {
        "destination" => FollowUpComponentCodes.Destinations,
        "dates" => FollowUpComponentCodes.TravelDates,
        "nights" => FollowUpComponentCodes.Nights,
        "budget" => FollowUpComponentCodes.Price,
        "theme" => FollowUpComponentCodes.Themes,
        "amenities" => FollowUpComponentCodes.Amenities,
        _ => FollowUpComponentCodes.Activities
    };

    private static void AddIfSet(List<AppliedFilter> filters, string name, string? value, string controlCd)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            filters.Add(new(name, value.Trim(), controlCd));
        }
    }

    private static List<FollowupOptions> ToFollowupOptions(IEnumerable<string> options) =>
        options.Select(option => new FollowupOptions { Question = option }).ToList();

    private static string? FirstOf(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    private static bool HasFilters(PackageConversationState state) =>
        new[]
        {
            state.HotelThemes, state.Amenities, state.Activities, state.HotelName,
            state.MinPrice, state.MaxPrice, state.MinHotelRating, state.MaxHotelRating
        }.Any(value => !string.IsNullOrWhiteSpace(value));

    // "Oct 22 to Oct 29, 2026", "from Oct 22, 2026", "December", or null.
    private static string? DatesText(PackageConversationState state)
    {
        var departure = PackageTripDates.TryParseDate(state.DepartureDate);
        var returnDate = PackageTripDates.TryParseDate(state.ReturnDate);

        if (departure is not null && returnDate is not null)
        {
            // "to", never a spaced dash: the front end splits a label on " - " into headline and subtitle.
            return $"{departure.Value.ToString("MMM d", CultureInfo.InvariantCulture)} to {returnDate.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
        }

        if (departure is not null)
        {
            return $"from {departure.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
        }

        return string.IsNullOrWhiteSpace(state.Month) ? null : state.Month.Trim();
    }

    private static string NightsText(string nights) =>
        nights == "1" ? "1 night" : $"{nights} nights";

    // "$1,000 to $2,000", "up to $2,000", "from $1,000", or null.
    private static string? BudgetText(string? min, string? max)
    {
        var low = Money(min);
        var high = Money(max);

        return (low, high) switch
        {
            (not null, not null) => $"{low} to {high}",
            (null, not null) => $"up to {high}",
            (not null, null) => $"from {low}",
            _ => null
        };
    }

    private static string? Money(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var digits = new string(value.Where(char.IsDigit).ToArray());

        return decimal.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount > 0
            ? amount.ToString("$#,0", CultureInfo.InvariantCulture)
            : value.Trim();
    }

    // "to Cancun for Oct 22 to Oct 29, 2026 (7 nights)", "to Cancun in December", or "matching your search".
    private static string Describe(PackageConversationState? state)
    {
        if (state is null)
        {
            return "matching your search";
        }

        var parts = new List<string>();
        var destination = FirstOf(state.Destination, state.DestinationCode);

        if (destination is not null)
        {
            parts.Add($"to {destination}");
        }

        var dates = DatesText(state);
        var nights = string.IsNullOrWhiteSpace(state.Nights) ? string.Empty : $" ({state.Nights.Trim()} nights)";

        if (dates is not null)
        {
            var hasDay = PackageTripDates.TryParseDate(state.DepartureDate) is not null;
            parts.Add($"{(hasDay ? (dates.StartsWith("from ", StringComparison.Ordinal) ? "leaving " + dates[5..] : "for " + dates) : "in " + dates)}{nights}");
        }

        return parts.Count == 0 ? "matching your search" : string.Join(" ", parts);
    }
}

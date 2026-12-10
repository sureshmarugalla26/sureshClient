using System.Globalization;
using System.Text.RegularExpressions;
using MCPClient.API.Models;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Services;

/// <summary>
/// Keeps DepartureDate, ReturnDate and Nights consistent after a merge, so a picked date range is
/// never asked "how long" again and a nights answer never contradicts the picked dates. Pure.
/// What the user said this turn wins: a new date range sets Nights; new Nights (or a new departure)
/// moves ReturnDate.
/// </summary>
public static class PackageTripDates
{
    private const string OutputFormat = "yyyy-MM-dd";
    private const int MaxNights = 30;

    private static readonly string[] Formats =
    [
        "yyyy-MM-dd", "yyyy-M-d", "yyyy-MMM-dd", "yyyy-MMM-d", "MM/dd/yyyy", "M/d/yyyy", "yyyy/MM/dd", "dd-MMM-yyyy", "MMM d, yyyy", "MMMM d, yyyy"
    ];

    /// <summary>
    /// Lays the calendar's dates over this turn's extraction: a picked end replaces the model's.
    /// Returns true when the pick is unusable (return on or before departure, or over the limit): it
    /// is then ignored whole and the dates must be asked for, not guessed.
    /// </summary>
    public static bool ApplyPicked(PackageExtractionResult current, ChatRequestInputs? picked)
    {
        ArgumentNullException.ThrowIfNull(current);

        if (picked is null)
        {
            return false;
        }

        var departure = TryParse(picked.DepartureDate);
        var returnDate = TryParse(picked.ReturnDate);

        if (departure is not null && returnDate is not null && !IsStay(departure.Value, returnDate.Value))
        {
            return true;
        }

        if (departure is not null)
        {
            current.DepartureDate = departure.Value.ToString(OutputFormat, CultureInfo.InvariantCulture);
        }

        if (returnDate is not null)
        {
            current.ReturnDate = returnDate.Value.ToString(OutputFormat, CultureInfo.InvariantCulture);
        }

        // A full range sets the length; a nights value the model read from the same text must not fight it.
        if (departure is not null && returnDate is not null)
        {
            current.Nights = null;
        }

        return false;
    }

    /// <summary>
    /// Returns true when the travel dates are unusable and must be asked for: a date given this turn
    /// that cannot be read, a range that is not a valid stay, or one end left stale by a change to the
    /// other. Unusable dates are cleared, never searched.
    /// </summary>
    public static bool Reconcile(PackageExtractionResult merged, PackageExtractionResult current)
    {
        ArgumentNullException.ThrowIfNull(merged);
        ArgumentNullException.ThrowIfNull(current);

        var needsDates = false;

        if (IsUnreadable(current.DepartureDate))
        {
            merged.DepartureDate = null;
            needsDates = true;
        }

        if (IsUnreadable(current.ReturnDate))
        {
            merged.ReturnDate = null;
            needsDates = true;
        }

        var departure = TryParse(merged.DepartureDate);
        var returnDate = TryParse(merged.ReturnDate);

        var newDeparture = TryParse(current.DepartureDate) is not null;
        var newReturn = TryParse(current.ReturnDate) is not null;
        var currentNights = TryParseNights(current.Nights);

        if (!(newDeparture && newReturn) && departure is not null)
        {
            // This turn changed the length (or only the departure): move the return date to match.
            var nights = currentNights ?? (newDeparture ? TryParseNights(merged.Nights) : null);

            if (nights is not null)
            {
                merged.ReturnDate = departure.Value.AddDays(nights.Value).ToString(OutputFormat, CultureInfo.InvariantCulture);
                return needsDates;
            }
        }

        if (departure is null || returnDate is null)
        {
            return needsDates;
        }

        if (IsStay(departure.Value, returnDate.Value))
        {
            merged.Nights = (returnDate.Value.DayNumber - departure.Value.DayNumber).ToString(CultureInfo.InvariantCulture);
            return needsDates;
        }

        // Not a valid stay. A bad range given whole is dropped whole; when only one end moved, the
        // other end is the stale one.
        if (newDeparture == newReturn)
        {
            merged.DepartureDate = null;
            merged.ReturnDate = null;
        }
        else if (newReturn)
        {
            merged.DepartureDate = null;
        }
        else
        {
            merged.ReturnDate = null;
        }

        return true;
    }

    private static bool IsStay(DateOnly departure, DateOnly returnDate) =>
        (returnDate.DayNumber - departure.DayNumber) is > 0 and <= MaxNights;

    private static bool IsUnreadable(string? value) =>
        !string.IsNullOrWhiteSpace(value) && TryParse(value) is null;

    /// <summary>The furthest ahead a year-less date is read as; beyond it, rolling a past date forward is a guess.</summary>
    private const int MaxDaysAhead = 330;

    /// <summary>
    /// Makes this turn's dates bookable. A date already past (the model chose last year for "Nov 9")
    /// moves forward a year when that lands within <see cref="MaxDaysAhead"/> days; otherwise both
    /// dates are cleared and true is returned, so they are asked for rather than searched.
    /// </summary>
    public static bool RollPastDates(PackageExtractionResult current, DateOnly today) =>
        RollPastDates(current, null, today, out _, out _);

    /// <param name="userPrompt">
    /// The guest's words. A past date whose year they wrote ("2026-10-01", "October 1, 2026") is what
    /// they asked for, not a misread year: it is never moved, only asked for again. Null: no words to check.
    /// </param>
    /// <param name="past">The date that had passed, when true is returned, so the question can name it.</param>
    /// <param name="pastReturn">The return date, when the whole range had passed, so the question can name both.</param>
    public static bool RollPastDates(PackageExtractionResult current, string? userPrompt, DateOnly today, out DateOnly? past, out DateOnly? pastReturn)
    {
        ArgumentNullException.ThrowIfNull(current);

        past = null;
        pastReturn = null;

        var tomorrow = today.AddDays(1);
        var departure = TryParse(current.DepartureDate);
        var returnDate = TryParse(current.ReturnDate);
        var first = departure ?? returnDate;

        if (first is null || first.Value >= tomorrow)
        {
            return false;
        }

        var rolled = first.Value.AddYears(1);

        if (rolled < tomorrow
            || rolled.DayNumber - today.DayNumber > MaxDaysAhead
            || SaysYear(userPrompt, first.Value.Year)
            || PackagePromptDates.Read(userPrompt, today).Dates.Contains(first.Value))
        {
            past = first;
            pastReturn = departure is not null && returnDate is not null && returnDate.Value < tomorrow ? returnDate : null;
            current.DepartureDate = null;
            current.ReturnDate = null;
            return true;
        }

        if (departure is not null)
        {
            current.DepartureDate = departure.Value.AddYears(1).ToString(OutputFormat, CultureInfo.InvariantCulture);
        }

        if (returnDate is not null)
        {
            current.ReturnDate = returnDate.Value.AddYears(1).ToString(OutputFormat, CultureInfo.InvariantCulture);
        }

        return false;
    }

    /// <summary>
    /// The question for a date that has already passed: names it, so the guest knows why they are
    /// asked again, and keeps the stay length they gave. Matches the front end's calendar wording.
    /// </summary>
    public static string PastDateQuestion(DateOnly past, string? nights) =>
        PastDateQuestion(past, null, nights);

    /// <summary>
    /// As above; when the return date had passed too, both are named: "Your selected travel dates
    /// (October 1–5, 2026) have already passed."
    /// </summary>
    public static string PastDateQuestion(DateOnly past, DateOnly? pastReturn, string? nights) =>
        PastPeriodQuestion(Period(past, pastReturn).Text);

    /// <summary>
    /// The one response for every period that has passed - a date, a range, a month, a year or a
    /// relative period resolved to its dates. Exact wording; only the period in brackets changes:
    /// "Your selected travel month (December 2025) has already passed. When would you like to travel
    /// instead?" (The stay length is kept in the trip, not repeated.)
    /// </summary>
    public static string PastPeriodQuestion(string period) =>
        $"Your selected travel month ({period}) has already passed. When would you like to travel instead?";

    private const string Passed = "already passed";
    private const string Beyond = "beyond our booking window";

    /// <summary>A period the guest asked for: what it is ("date", "dates", "month") and how it reads.</summary>
    private readonly record struct SelectedPeriod(string Noun, string Text, bool Plural);

    /// <summary>
    /// The one message for every period that cannot be booked, worded for what the guest gave:
    /// "Your selected travel dates (November 1–5, 2026) have already passed.", "Your selected travel
    /// date (November 1, 2026) has already passed.", "Your selected travel month (December 2025) has
    /// already passed." - or "is/are beyond our booking window" - then "When would you like to travel
    /// instead?" ("date", "month" and "when … travel" open the front end's calendar.)
    /// </summary>
    private static string PeriodQuestion(SelectedPeriod period, string reason, string? nights)
    {
        var verb = reason == Passed
            ? (period.Plural ? "have" : "has")
            : (period.Plural ? "are" : "is");

        return $"Your selected travel {period.Noun} ({period.Text}) {verb} {reason}. When would you like to travel instead?{Stay(nights)}";
    }

    // "November 1, 2026", or the range when a later return is known.
    private static SelectedPeriod Period(DateOnly departure, DateOnly? returnDate) =>
        returnDate is { } end && end > departure
            ? new("dates", Range(departure, end), true)
            : new("date", departure.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture), false);

    private static SelectedPeriod MonthPeriod(DateOnly month) =>
        new("month", month.ToString("MMMM yyyy", CultureInfo.InvariantCulture), false);

    // "October 1–5, 2026", "October 30–November 2, 2026", "December 30, 2025–January 2, 2026".
    internal static string Range(DateOnly start, DateOnly end)
    {
        var to = end.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

        if (start.Year != end.Year)
        {
            return $"{start.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}–{to}";
        }

        return start.Month == end.Month
            ? $"{start.ToString("MMMM d", CultureInfo.InvariantCulture)}–{end.ToString("d, yyyy", CultureInfo.InvariantCulture)}"
            : $"{start.ToString("MMMM d", CultureInfo.InvariantCulture)}–{to}";
    }

    private static string Stay(string? nights) =>
        TryParseNights(nights) is { } length
            ? $" I'll keep it to {length} {(length == 1 ? "night" : "nights")}."
            : string.Empty;

    // The year written as a year ("2026-10-01", "Oct 1, 2026", "10/1/2026") - not a price like "$2026".
    private static bool SaysYear(string? text, int year) =>
        !string.IsNullOrWhiteSpace(text)
        && Regex.IsMatch(
            text,
            $@"(?<![\d$]){year.ToString(CultureInfo.InvariantCulture)}(?!\d|,\d)",
            RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));

    /// <summary>
    /// The month counterpart of <see cref="RollPastDates(PackageExtractionResult, string?, DateOnly, out DateOnly?, out DateOnly?)"/>:
    /// a month before this one ("Cancun December 2025", "last December", "October last year") is cleared
    /// and true returned, so it is asked for rather than quietly searched as next December. The year
    /// is read from the guest's words first (<see cref="PackagePromptDates"/>; the model is told to keep
    /// months in the future and drops it), then from the extracted Month. This month is never past,
    /// even with days of it gone; a month without a year is left alone. Only checked when this turn
    /// gave no exact date, which wins over a month.
    /// </summary>
    /// <param name="past">The first day of the month that had passed, when true is returned.</param>
    public static bool DropPastMonth(PackageExtractionResult current, string? userPrompt, DateOnly today, out DateOnly? past)
    {
        ArgumentNullException.ThrowIfNull(current);

        past = null;

        if (!string.IsNullOrWhiteSpace(current.DepartureDate) || !string.IsNullOrWhiteSpace(current.ReturnDate))
        {
            return false;
        }

        var extracted = PackagePromptDates.MonthNumber(current.Month);
        var month = SaidMonth(userPrompt, extracted, today) ?? SaidMonth(current.Month, extracted, today);

        if (month is null || month.Value >= new DateOnly(today.Year, today.Month, 1))
        {
            return false;
        }

        past = month;
        current.Month = null;
        return true;
    }

    /// <summary>The question for a month that has already passed, in the common wording ("Your selected travel month (December 2025) has already passed …").</summary>
    public static string PastMonthQuestion(DateOnly month, string? nights) =>
        PastPeriodQuestion(MonthPeriod(month).Text);

    /// <summary>
    /// Packages book up to <see cref="MaxDaysAhead"/> days ahead. A departure after that, or a month
    /// with no bookable day ("December 2027", "December next year"), is cleared and true returned, so it
    /// is asked for: a month search reads only the month's name and would quietly find this year's
    /// December instead. A month partly inside the window is kept. Run after the past-date checks.
    /// </summary>
    /// <param name="question">The question naming the period, in the common wording, when true is returned.</param>
    public static bool DropBeyondWindow(PackageExtractionResult current, string? userPrompt, DateOnly today, out string? question)
    {
        ArgumentNullException.ThrowIfNull(current);

        question = null;

        var lastBookable = today.AddDays(MaxDaysAhead);

        if (TryParse(current.DepartureDate) is { } departure)
        {
            if (departure <= lastBookable)
            {
                return false;
            }

            question = PeriodQuestion(Period(departure, TryParse(current.ReturnDate)), Beyond, current.Nights);
            current.DepartureDate = null;
            current.ReturnDate = null;
            return true;
        }

        if (!string.IsNullOrWhiteSpace(current.ReturnDate))
        {
            return false;
        }

        var extracted = PackagePromptDates.MonthNumber(current.Month);
        var month = SaidMonth(userPrompt, extracted, today) ?? SaidMonth(current.Month, extracted, today);

        if (month is null || month.Value <= lastBookable)
        {
            return false;
        }

        question = PeriodQuestion(MonthPeriod(month.Value), Beyond, current.Nights);
        current.Month = null;
        return true;
    }

    // The first travel month the text names with its year; when the model extracted a month, only that month counts.
    private static DateOnly? SaidMonth(string? text, int? extracted, DateOnly today) =>
        PackagePromptDates.Read(text, today).Months
            .Cast<DateOnly?>()
            .FirstOrDefault(month => extracted is null || month!.Value.Month == extracted);

    /// <summary>Reads a stored travel date in any of the formats the model returns; null when it cannot.</summary>
    public static DateOnly? TryParseDate(string? value) => TryParse(value);

    private static DateOnly? TryParse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return DateOnly.TryParseExact(value.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }

    private static int? TryParseNights(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var digits = new string(value.Trim().TakeWhile(char.IsDigit).ToArray());

        // Anything outside a plausible stay is noise from the model, not a length to compute with.
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var nights) && nights is > 0 and <= MaxNights
            ? nights
            : null;
    }
}

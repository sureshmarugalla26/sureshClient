using System.Globalization;
using System.Text.RegularExpressions;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Services;

/// <summary>
/// Reads the travel dates the guest typed, deterministically, so a date the model missed or misread
/// is still checked before any search. Pure.
/// <para>
/// Only explicit date expressions are read, each with fixed formats - never a general date parse over
/// every number, so budgets ("$2,500"), ratings ("4.5 stars"), nights ("5 nights") and phone numbers
/// are not dates:
/// </para>
/// <list type="bullet">
/// <item>ISO: 2026-10-01.</item>
/// <item>Hyphenated, day first: 12-12-25, 12-12-2025 (month first only when day first is no date: 12-25-26).</item>
/// <item>Slashed: 12/12/2025, 25/12/26. The app has no day/month order for typed dates, so a slash date
/// that reads both ways (03/04/2026) is not guessed: the guest is asked which they meant.</item>
/// <item>Month names: October 1, 2026 · 1 October 2026 · 1st December 2025 · December 2025.</item>
/// <item>Relative months: next/this/last December · December next/this/last year · October last year.</item>
/// </list>
/// <para>
/// Two-digit years are 2000 + yy (25 is 2025): travel is never booked in the 1900s, and no runtime
/// parse default is relied on. A date the guest describes as past experience or gives as an example
/// ("we went on 12-12-2025", "for example 1/1/2025") is not the trip, and is reported apart.
/// </para>
/// </summary>
public static class PackagePromptDates
{
    /// <summary>What the guest's words say about when they travel.</summary>
    /// <param name="Dates">Exact travel dates, in the order written.</param>
    /// <param name="Months">Travel months (their first day), in the order written.</param>
    /// <param name="Historical">Dates and months written as past experience or an example - not the trip.</param>
    /// <param name="Ambiguous">The two readings of the first travel date that reads both ways, else empty.</param>
    /// <param name="Unreadable">A travel date was written that is no date (31-02-2026).</param>
    public sealed record Reading(
        IReadOnlyList<DateOnly> Dates,
        IReadOnlyList<DateOnly> Months,
        IReadOnlyList<DateOnly> Historical,
        IReadOnlyList<DateOnly> Ambiguous,
        bool Unreadable)
    {
        public static readonly Reading None = new([], [], [], [], false);

        public DateOnly? Departure => Dates.Count > 0 ? Dates[0] : null;

        /// <summary>The second date, when it comes after the first.</summary>
        public DateOnly? Return => Dates.Count > 1 && Dates[1] > Dates[0] ? Dates[1] : null;
    }

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(100);

    private const string MonthName =
        @"(?<month>jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\.?";
    private const string Day = @"(?<day>\d{1,2})(?:st|nd|rd|th)?";
    private const string FullYear = @"(?<year>20\d{2})";

    // A numeric date stands alone: not part of a longer number, a price, a phone number or a decimal.
    private const string Before = @"(?<![\d$.\-/])";
    private const string After = @"(?![\d]|[.\-/]\d)";

    private static readonly Regex Iso = new($@"{Before}(?<year>\d{{4}})-(?<m>\d{{1,2}})-(?<d>\d{{1,2}}){After}", Options, Timeout);
    private static readonly Regex Hyphen = new($@"{Before}(?<d>\d{{1,2}})-(?<m>\d{{1,2}})-(?<year>\d{{2}}|\d{{4}}){After}", Options, Timeout);
    private static readonly Regex Slash = new($@"{Before}(?<a>\d{{1,2}})/(?<b>\d{{1,2}})/(?<year>\d{{2}}|\d{{4}}){After}", Options, Timeout);
    // A range with its year written once: "Oct 22 to Oct 29, 2026", "October 1–5, 2026", "Dec 30 - Jan 2, 2027".
    private const string To = @"\s*(?:to|until|through|thru|till|-|–|—)\s*";
    private static readonly Regex MonthDayRange = new(
        $@"\b{MonthName.Replace("<month>", "<month1>", StringComparison.Ordinal)}\s+(?<day1>\d{{1,2}})(?:st|nd|rd|th)?{To}(?:{MonthName.Replace("<month>", "<month2>", StringComparison.Ordinal)}\s+)?(?<day2>\d{{1,2}})(?:st|nd|rd|th)?,?\s+{FullYear}\b",
        Options,
        Timeout);

    // "1 to 5 October 2026", "1st Oct to 5th Oct 2026", "30 Dec - 2 Jan 2027".
    private static readonly Regex DayMonthRange = new(
        $@"\b(?<day1>\d{{1,2}})(?:st|nd|rd|th)?(?:\s+(?:of\s+)?{MonthName.Replace("<month>", "<month1>", StringComparison.Ordinal)})?{To}(?<day2>\d{{1,2}})(?:st|nd|rd|th)?\s+(?:of\s+)?{MonthName.Replace("<month>", "<month2>", StringComparison.Ordinal)},?\s+{FullYear}\b",
        Options,
        Timeout);

    private static readonly Regex MonthDayYear = new($@"\b{MonthName}\s+{Day},?\s+{FullYear}\b", Options, Timeout);
    private static readonly Regex DayMonthYear = new($@"\b{Day}\s+(?:of\s+)?{MonthName},?\s+{FullYear}\b", Options, Timeout);
    private static readonly Regex MonthYear = new($@"\b{MonthName},?\s+(?:of\s+)?{FullYear}\b", Options, Timeout);
    private static readonly Regex MonthRelativeYear = new($@"\b{MonthName}\s+(?:of\s+)?(?<rel>next|this|last)\s+year\b", Options, Timeout);
    private static readonly Regex RelativeMonth = new($@"\b(?<rel>next|this|last)\s+{MonthName}\b", Options, Timeout);

    // Where a clause starts: punctuation, or a word that turns from one thought to the next.
    private static readonly Regex ClauseBreak = new(@"[!?;,]|\.\s|\b(?:but|and|now|so|then|however|instead)\b", Options, Timeout);

    // In the same clause before a date: it is something that happened, or an example, not the trip.
    private static readonly Regex PastCue = new(
        @"\b(?:went|visited|stayed|traveled|travelled|ago|remember|last\s+time|last\s+trip|for\s+example|for\s+instance|such\s+as|example|eg)\b",
        Options,
        Timeout);

    private static readonly Regex PastAfter = new(@"^\s*(?:was|were)\b", Options, Timeout);

    private static readonly string[] MonthNames =
        ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    private enum Kind
    {
        Date,
        Month,
        Ambiguous,
        Unreadable
    }

    private sealed record Hit(int Index, Kind Kind, DateOnly Value, DateOnly Other, bool Historical);

    /// <summary>Reads <paramref name="text"/> against <paramref name="today"/> (for "next December" and the like).</summary>
    public static Reading Read(string? text, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Reading.None;
        }

        // "e.g." would end a clause at its dots; read it as one word.
        var original = Regex.Replace(text, @"\be\.g\.", "eg  ", Options, Timeout);
        var working = original.ToCharArray();
        var hits = new List<Hit>();

        // Most specific first; each match is blanked so a shorter pattern cannot read it again.
        Collect(Iso, working, original, hits, m => ExactDate(Int(m, "year"), Int(m, "m"), Int(m, "d")));
        Collect(Hyphen, working, original, hits, m => DayFirst(Int(m, "d"), Int(m, "m"), Year(m)));
        Collect(Slash, working, original, hits, m => EitherOrder(Int(m, "a"), Int(m, "b"), Year(m)));
        CollectRange(MonthDayRange, working, original, hits, m => MonthNumber(m.Groups["month1"].Value), m => MonthNumber(m.Groups["month2"].Value));
        CollectRange(DayMonthRange, working, original, hits, m => MonthNumber(m.Groups["month1"].Value), m => MonthNumber(m.Groups["month2"].Value));
        Collect(MonthDayYear, working, original, hits, m => ExactDate(Int(m, "year"), MonthNumber(m.Groups["month"].Value) ?? 0, Int(m, "day")));
        Collect(DayMonthYear, working, original, hits, m => ExactDate(Int(m, "year"), MonthNumber(m.Groups["month"].Value) ?? 0, Int(m, "day")));
        Collect(MonthYear, working, original, hits, m => WholeMonth(Int(m, "year"), MonthNumber(m.Groups["month"].Value)));
        Collect(MonthRelativeYear, working, original, hits, m => WholeMonth(RelativeYear(m.Groups["rel"].Value, today), MonthNumber(m.Groups["month"].Value)));
        Collect(RelativeMonth, working, original, hits, m => RelativeMonthOf(m.Groups["rel"].Value, MonthNumber(m.Groups["month"].Value), today));

        hits.Sort((a, b) => a.Index.CompareTo(b.Index));

        var trip = hits.Where(hit => !hit.Historical).ToList();
        var ambiguous = trip.FirstOrDefault(hit => hit.Kind == Kind.Ambiguous);

        return new Reading(
            trip.Where(hit => hit.Kind == Kind.Date).Select(hit => hit.Value).ToList(),
            trip.Where(hit => hit.Kind == Kind.Month).Select(hit => hit.Value).ToList(),
            hits.Where(hit => hit.Historical && hit.Kind is Kind.Date or Kind.Month).Select(hit => hit.Value).ToList(),
            ambiguous is null ? [] : [ambiguous.Value, ambiguous.Other],
            trip.Any(hit => hit.Kind == Kind.Unreadable));
    }

    /// <summary>
    /// Lays what the guest typed over this turn's extraction, so the deterministic reading decides
    /// where the model missed or misread a date. Returns true when the dates must be asked for: a date
    /// that reads two ways (<paramref name="clarification"/> is then the question) or is no date.
    /// A date the guest gave as past experience or an example is taken out of the extraction.
    /// </summary>
    public static bool Apply(Reading typed, PackageExtractionResult current, DateOnly today, out string? clarification)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(current);

        clarification = null;

        if (typed.Ambiguous.Count == 2 || typed.Unreadable)
        {
            if (typed.Ambiguous.Count == 2)
            {
                clarification = ClarifyQuestion(typed.Ambiguous[0], typed.Ambiguous[1]);
            }

            current.DepartureDate = null;
            current.ReturnDate = null;
            return true;
        }

        var departure = PackageTripDates.TryParseDate(current.DepartureDate);
        var returnDate = PackageTripDates.TryParseDate(current.ReturnDate);

        // The model took a date the guest described as past experience for the trip.
        if (departure is { } read && typed.Historical.Contains(read) && !typed.Dates.Contains(read))
        {
            current.DepartureDate = null;
            current.ReturnDate = null;
            departure = returnDate = null;
        }

        if (typed.Departure is { } typedDeparture)
        {
            if (departure != typedDeparture)
            {
                // Missed or misread: the typed date wins. A return read against the wrong departure goes too
                // (the nights, if given, set it again).
                current.DepartureDate = Format(typedDeparture);
                current.ReturnDate = typed.Return is { } typedReturn ? Format(typedReturn) : null;
                current.Month = null;
            }
            else if (typed.Return is { } typedReturn && returnDate != typedReturn)
            {
                current.ReturnDate = Format(typedReturn);
            }

            return false;
        }

        // A month the model missed: kept when it is the one a month search finds (its next occurrence).
        if (typed.Months.Count > 0
            && departure is null
            && returnDate is null
            && string.IsNullOrWhiteSpace(current.Month))
        {
            var month = typed.Months[0];
            var name = month.ToString("MMMM", CultureInfo.InvariantCulture);

            if (PackageVocabulary.MonthWindow(name, today) is { } window
                && window.Start.Year == month.Year
                && window.Start.Month == month.Month)
            {
                current.Month = name;
            }
        }

        return false;
    }

    /// <summary>"Which date did you mean: March 4, 2026 or April 3, 2026?" ("date" opens the front end's calendar).</summary>
    public static string ClarifyQuestion(DateOnly first, DateOnly second) =>
        $"Which date did you mean: {first.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)} or {second.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}?";

    /// <summary>The month number of a month name or its first three letters; null when it is none.</summary>
    public static int? MonthNumber(string? name)
    {
        var word = name?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

        if (word is null || word.Length < 3)
        {
            return null;
        }

        var index = Array.IndexOf(MonthNames, word[..3].ToLowerInvariant());

        return index < 0 ? null : index + 1;
    }

    private static void Collect(Regex pattern, char[] working, string original, List<Hit> hits, Func<Match, (Kind Kind, DateOnly Value, DateOnly Other)?> read)
    {
        foreach (Match match in pattern.Matches(new string(working)))
        {
            if (read(match) is not { } value)
            {
                continue;
            }

            hits.Add(new Hit(match.Index, value.Kind, value.Value, value.Other, IsHistorical(original, match.Index, match.Index + match.Length)));
            Array.Fill(working, ' ', match.Index, match.Length);
        }
    }

    // A range with one year: the missing month is the other end's; a start month after the end
    // month ("Dec 30 - Jan 2, 2027") is the year before.
    private static void CollectRange(Regex pattern, char[] working, string original, List<Hit> hits, Func<Match, int?> startMonth, Func<Match, int?> endMonth)
    {
        foreach (Match match in pattern.Matches(new string(working)))
        {
            var end = endMonth(match) ?? startMonth(match);
            var start = startMonth(match) ?? end;

            if (start is not { } startNumber || end is not { } endNumber)
            {
                continue;
            }

            var year = Int(match, "year");
            var historical = IsHistorical(original, match.Index, match.Index + match.Length);
            var from = ExactDate(startNumber > endNumber ? year - 1 : year, startNumber, Int(match, "day1"))!.Value;
            var to = ExactDate(year, endNumber, Int(match, "day2"))!.Value;

            hits.Add(new Hit(match.Index, from.Item1, from.Item2, from.Item3, historical));
            hits.Add(new Hit(match.Index + 1, to.Item1, to.Item2, to.Item3, historical));
            Array.Fill(working, ' ', match.Index, match.Length);
        }
    }

    /// <summary>True when the words at [start, end) are past experience or an example, not the trip (shared with <see cref="PackagePastPeriods"/>).</summary>
    internal static bool IsHistorical(string text, int start, int end)
    {
        var clauseStart = 0;

        foreach (Match boundary in ClauseBreak.Matches(text[..start]))
        {
            clauseStart = boundary.Index + boundary.Length;
        }

        return PastCue.IsMatch(text[clauseStart..start]) || PastAfter.IsMatch(text[end..]);
    }

    private static (Kind, DateOnly, DateOnly)? ExactDate(int year, int month, int day) =>
        IsDate(year, month, day)
            ? (Kind.Date, new DateOnly(year, month, day), default)
            : (Kind.Unreadable, default, default);

    // Hyphenated dates are day first; month first only when day first is no date.
    private static (Kind, DateOnly, DateOnly)? DayFirst(int day, int month, int year) =>
        IsDate(year, month, day) ? ExactDate(year, month, day) : ExactDate(year, day, month);

    // Slashed dates follow no fixed order here: one valid reading is taken, two are asked about.
    private static (Kind, DateOnly, DateOnly)? EitherOrder(int a, int b, int year)
    {
        var dayFirst = IsDate(year, b, a);
        var monthFirst = IsDate(year, a, b);

        if (dayFirst && monthFirst && a != b)
        {
            return (Kind.Ambiguous, new DateOnly(year, a, b), new DateOnly(year, b, a));
        }

        return dayFirst ? ExactDate(year, b, a) : ExactDate(year, a, b);
    }

    private static (Kind, DateOnly, DateOnly)? WholeMonth(int year, int? month) =>
        month is { } number ? (Kind.Month, new DateOnly(year, number, 1), default) : null;

    // next: the first one after this month; this: this year's; last: the latest one before this month.
    private static (Kind, DateOnly, DateOnly)? RelativeMonthOf(string relative, int? month, DateOnly today)
    {
        if (month is not { } number)
        {
            return null;
        }

        var year = relative.ToLowerInvariant() switch
        {
            "next" => number > today.Month ? today.Year : today.Year + 1,
            "last" => number < today.Month ? today.Year : today.Year - 1,
            _ => today.Year
        };

        return WholeMonth(year, number);
    }

    private static int RelativeYear(string relative, DateOnly today) => relative.ToLowerInvariant() switch
    {
        "next" => today.Year + 1,
        "last" => today.Year - 1,
        _ => today.Year
    };

    private static bool IsDate(int year, int month, int day) =>
        year is >= 2000 and <= 2099 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month);

    private static int Year(Match match)
    {
        var year = Int(match, "year");

        // Two-digit years are this century: 25 is 2025.
        return match.Groups["year"].Value.Length == 2 ? 2000 + year : year;
    }

    private static int Int(Match match, string group) =>
        int.Parse(match.Groups[group].Value, NumberStyles.None, CultureInfo.InvariantCulture);

    private static string Format(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

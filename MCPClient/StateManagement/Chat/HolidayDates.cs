using System.Globalization;
using System.Text.RegularExpressions;

namespace MCPClient.API.StateManagement.Chat;

/// <summary>
/// Spec 0015: reads a US holiday named in a package trip request and turns it into a departure date
/// (and, for a second holiday, a return date). Pure and static; a regex timeout reads as "no holiday".
/// This is the trip's holiday, not <c>PackageParty</c>'s occasion (honeymoon), which is its purpose.
/// </summary>
public static class HolidayDates
{
    public sealed record Match(string Name, DateOnly Departure, DateOnly? Return);

    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

    // Rev 4: the cost is bounded by these, not by the message length.
    private const int MaxRead = 500;
    private const int QualifierWindow = 40;
    private const int MaxPhrases = 4;
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private const string Apostrophe = "['’]?";
    private const string NumberWords = @"(?:nights?|stars?|days?|years?|hours?|adults?|kids?|child(?:ren)?|people|guests?)";
    private const string Day = @"(?:3[01]|[12]\d|0?[1-9])";
    private const string Months = @"(?:jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sept?(?:ember)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)";

    private sealed record Holiday(string Name, Regex Phrases, Func<int, DateOnly> DateIn);

    private static Regex Rx(string pattern) => new(pattern, Options, Timeout);

    private static readonly Holiday[] Holidays =
    [
        new("New Year's Day", Rx($@"\bnew\s+year{Apostrophe}s?(?:\s+day)?(?!\s+eve)\b"), year => new DateOnly(year, 1, 1)),
        new("Valentine's Day", Rx($@"\bvalentine{Apostrophe}s(?:\s+day)?\b"), year => new DateOnly(year, 2, 14)),
        new("Easter", Rx(@"\beaster(?:\s+sunday)?\b"), EasterSunday),
        new("Memorial Day", Rx(@"\bmemorial\s+day\b"), year => LastWeekday(year, 5, DayOfWeek.Monday)),
        new("Independence Day", Rx(@"\bindependence\s+day\b|\bjuly\s+4(?:th)?(?!\d)|\b4th\s+of\s+july\b|\bfourth\s+of\s+july\b"), year => new DateOnly(year, 7, 4)),
        new("Labor Day", Rx(@"\blabou?r\s+day\b"), year => NthWeekday(year, 9, DayOfWeek.Monday, 1)),
        new("Halloween", Rx(@"\bhalloween\b"), year => new DateOnly(year, 10, 31)),
        new("Thanksgiving", Rx(@"\bthanksgiving\b"), year => NthWeekday(year, 11, DayOfWeek.Thursday, 4)),
        new("Christmas Eve", Rx(@"\b(?:christmas|xmas)\s+eve\b"), year => new DateOnly(year, 12, 24)),
        new("Christmas Day", Rx(@"\bchristmas(?:\s+day)?\b|\bxmas\b"), year => new DateOnly(year, 12, 25)),
        new("New Year's Eve", Rx($@"\bnew\s+year{Apostrophe}s?\s+eve\b|\bnye\b"), year => new DateOnly(year, 12, 31))
    ];

    private static readonly Regex ForeignQualifier = Rx(
        $@"(?:mexican|mexico{Apostrophe}s|jamaican|jamaica{Apostrophe}s|chinese|lunar|canadian|canada{Apostrophe}s|bahamian|dominican|cuban|haitian|aruban|british|puerto\s+rican)\s+$");

    private static readonly Regex QuestionStart = Rx(@"^\s*(?:is|are|was|does|did|will|what|what['’]s|which|how|why|who|when)\b");
    private static readonly Regex TripWord = Rx(@"\b(?:packages?|trip|vacation|getaway|travel|fly|flights?|deals?|go|going|stay|book)\b");

    private static readonly Regex IsoDate = Rx(@"(?<!\d)\d{4}-\d{1,2}-\d{1,2}(?!\d)");
    private static readonly Regex SlashDate = Rx($@"(?<![\d/\-])(?:1[0-2]|0?[1-9])[/-]{Day}(?:[/-]\d{{2,4}})?(?![\d/\-])(?!\s*{NumberWords}\b)");
    private static readonly Regex MonthThenDay = Rx($@"\b({Months})\.?\s+{Day}(?:st|nd|rd|th)?(?!\d)\b");
    private static readonly Regex DayThenMonth = Rx($@"(?<![\d/\-]){Day}(?:st|nd|rd|th)?\s+(?:of\s+)?({Months})\b");
    private static readonly Regex JulyFourth = Rx(@"\bjuly\s+4(?:th)?(?!\d)|\b(?:4th|fourth)\s+of\s+july\b");

    // Rev 4: "July 4-11" / "July 4th-11" is the guest's own range, an explicit date.
    // Spec 0015 rev 5: "July 4-5 nights" is the holiday with a stay length, not a range - as for m/d.
    private static readonly Regex JulyFourthRange = Rx($@"\bjuly\s+4(?:th)?\s*[-–]\s*{Day}(?!\d)(?!\s*{NumberWords}\b)");

    // Matched at an index (\G), so nothing is copied.
    private static readonly Regex NumberWordAt = Rx($@"\G\s*{NumberWords}\b");

    private static readonly Regex YearAfter = Rx(@"\G\s*(20\d{2})(?!\d)");
    private static readonly Regex YearBefore = Rx(@"(?<!\d)(20\d{2})\s+$");

    /// <summary>
    /// The holiday <paramref name="message"/> asks to travel on, or null when none applies (a question
    /// about the holiday, an explicit date in the message, a foreign holiday, a year already past).
    /// </summary>
    public static Match? Find(string? message, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        try
        {
            return FindCore(message.Length > MaxRead ? message[..MaxRead] : message, today);
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static Match? FindCore(string message, DateOnly today)
    {
        if (IsQuestionAboutHoliday(message) || HasExplicitDate(message))
        {
            return null;
        }

        var found = Scan(message);

        if (found.Count == 0)
        {
            return null;
        }

        var first = found[0];
        var year = YearNear(message, first.Index, first.Length);
        DateOnly departure;

        if (year is { } given)
        {
            // A year said right beside the holiday is that year's date, and only when it is ahead.
            departure = first.Holiday.DateIn(given);

            if (departure <= today)
            {
                return null;
            }
        }
        else
        {
            departure = NextAfter(first.Holiday, today);
        }

        var second = found.FirstOrDefault(hit => hit.Holiday.Name != first.Holiday.Name);

        DateOnly? returnDate = second is null ? null : NextAfter(second.Holiday, departure);

        return new Match(first.Holiday.Name, departure, returnDate);
    }

    private sealed record Hit(Holiday Holiday, int Index, int Length);

    // The first holiday phrases in the message (at most MaxPhrases), the longer phrase winning an overlap
    // ("christmas eve" is not "christmas"), foreign-qualified ones dropped, in the order said.
    private static List<Hit> Scan(string message)
    {
        var hits = new List<Hit>();

        foreach (var holiday in Holidays)
        {
            foreach (var hit in holiday.Phrases.Matches(message).Cast<System.Text.RegularExpressions.Match>())
            {
                hits.Add(new Hit(holiday, hit.Index, hit.Length));
            }
        }

        var kept = new List<Hit>();

        foreach (var hit in hits.OrderByDescending(h => h.Length).ThenBy(h => h.Index))
        {
            if (!kept.Any(other => hit.Index < other.Index + other.Length && other.Index < hit.Index + hit.Length))
            {
                kept.Add(hit);
            }
        }

        return kept
            .OrderBy(hit => hit.Index)
            .Where(hit => !ForeignQualified(message, hit.Index))
            .Take(MaxPhrases)
            .ToList();
    }

    // Only the few words right before the phrase can qualify it, so only they are read.
    private static bool ForeignQualified(string message, int index)
    {
        var start = Math.Max(0, index - QualifierWindow);

        return ForeignQualifier.IsMatch(message.Substring(start, index - start));
    }

    private static int? YearNear(string message, int index, int length)
    {
        var after = YearAfter.Match(message, index + length);

        if (after.Success)
        {
            return int.Parse(after.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        var before = YearBefore.Match(message[..index]);

        return before.Success ? int.Parse(before.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    // The first date of the holiday strictly after the given day (the calendar books from tomorrow).
    private static DateOnly NextAfter(Holiday holiday, DateOnly day)
    {
        var date = holiday.DateIn(day.Year);

        return date > day ? date : holiday.DateIn(day.Year + 1);
    }

    private static bool IsQuestionAboutHoliday(string message) =>
        (message.TrimEnd().EndsWith('?') || QuestionStart.IsMatch(message)) && !TripWord.IsMatch(message);

    private static bool HasExplicitDate(string message)
    {
        // "July 4-11" is the guest's own range (rev 4); "July 4" alone is a holiday phrase, not a date.
        if (JulyFourthRange.IsMatch(message))
        {
            return true;
        }

        var text = JulyFourth.Replace(message, " ");

        if (IsoDate.IsMatch(text) || SlashDate.IsMatch(text))
        {
            return true;
        }

        // "may" and "march" are months only when capitalised, or when followed by a day number that is
        // not followed by a number word ("may 4 nights" is a modal and a length).
        foreach (var hit in MonthThenDay.Matches(text).Cast<System.Text.RegularExpressions.Match>())
        {
            var month = hit.Groups[1].Value;

            if (!IsAmbiguousMonth(month) || char.IsUpper(month[0]) || !NumberWordFollows(text, hit.Index + hit.Length))
            {
                return true;
            }
        }

        foreach (var hit in DayThenMonth.Matches(text).Cast<System.Text.RegularExpressions.Match>())
        {
            if (!IsAmbiguousMonth(hit.Groups[1].Value) || char.IsUpper(hit.Groups[1].Value[0]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAmbiguousMonth(string month) =>
        month.Equals("may", StringComparison.OrdinalIgnoreCase) || month.Equals("march", StringComparison.OrdinalIgnoreCase);

    private static bool NumberWordFollows(string text, int index) => NumberWordAt.IsMatch(text, index);

    private static DateOnly EasterSunday(int year)
    {
        // Anonymous Gregorian algorithm (Western Easter).
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = (19 * a + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + 2 * e + 2 * i - h - k) % 7;
        var m = (a + 11 * h + 22 * l) / 451;
        var month = (h + l - 7 * m + 114) / 31;
        var day = (h + l - 7 * m + 114) % 31 + 1;

        return new DateOnly(year, month, day);
    }

    private static DateOnly NthWeekday(int year, int month, DayOfWeek weekday, int n)
    {
        var first = new DateOnly(year, month, 1);
        var offset = ((int)weekday - (int)first.DayOfWeek + 7) % 7;

        return first.AddDays(offset + 7 * (n - 1));
    }

    private static DateOnly LastWeekday(int year, int month, DayOfWeek weekday)
    {
        var last = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        var back = ((int)last.DayOfWeek - (int)weekday + 7) % 7;

        return last.AddDays(-back);
    }
}

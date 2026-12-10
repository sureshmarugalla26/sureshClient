using System.Globalization;
using System.Text.RegularExpressions;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Services;

/// <summary>
/// A supplementary check, run after the existing past-date, past-month and booking-window checks:
/// travel periods those checks do not read - a year ("in 2025", "2025 trip", "last year") and relative
/// periods ("yesterday", "last week", "last weekend", "last month") - resolved against today. One that
/// has passed is reported, so it is asked for rather than searched. Pure.
/// <para>
/// It only speaks when the guest's words name no other travel period (an explicit date or month read
/// by <see cref="PackagePromptDates"/> is left to the existing checks), and never for words given as
/// past experience or an example ("last year we went to Cancun"). Years are read only after a travel
/// word ("in", "for", "during", "of", "year") or before "trip"/"vacation"/"holiday", from 2020 on, and
/// never next to a price word - so budgets ("under 2000", "$2025", "2025 dollars") are not years.
/// </para>
/// </summary>
public static class PackagePastPeriods
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(100);

    // "last", "previous" or "prior" week/weekend/month/year. Not "the last week of December" /
    // "last weekend in March": those name a part of a month.
    private static readonly Regex Relative = new(@"\b(?:yesterday|(?:last|previous|prior)\s+(?:week(?:end)?|month|year))\b(?!\s+(?:of|in)\b)", Options, Timeout);

    private static readonly Regex Year = new(
        @"(?:\b(?:in|for|during|of|year)\s+(?<year>20\d{2})\b(?!\s*(?:dollars?|usd|bucks|per|pp|\$)))"
        + @"|(?:(?<![\d$.,])\b(?<year>20\d{2})\s+(?:trip|vacation|holiday|getaway|travel)\b)",
        Options,
        Timeout);

    // A price word just before the year: it is an amount, not a year.
    private static readonly Regex PriceBefore = new(@"(?:\$|\b(?:under|over|below|above|budget|max|maximum|around|about|up\s+to))\s*(?:in|for|of)?\s*$", Options, Timeout);

    // After the period, in its clause: it is something that happened ("last year we went to Cancun").
    private static readonly Regex PastAfter = new(@"^[^!?;,.]*?\b(?:went|visited|stayed|traveled|travelled|booked|was|were)\b", Options, Timeout);

    private const int FirstYear = 2020;

    /// <summary>
    /// Clears the extracted "when" and returns true when the guest's words ask for a travel period
    /// that has passed; <paramref name="period"/> is then that period as it reads in the response
    /// ("2025", "October 2026", "November 16–22, 2026", "November 22, 2026").
    /// </summary>
    public static bool DropPastPeriod(PackageExtractionResult current, string? userPrompt, DateOnly today, out string? period)
    {
        ArgumentNullException.ThrowIfNull(current);

        period = null;

        if (string.IsNullOrWhiteSpace(userPrompt))
        {
            return false;
        }

        // An explicit date or month in the words is the existing checks' to judge.
        var typed = PackagePromptDates.Read(userPrompt, today);

        if (typed.Dates.Count > 0 || typed.Months.Count > 0 || typed.Ambiguous.Count > 0 || typed.Unreadable)
        {
            return false;
        }

        period = FirstPastPeriod(userPrompt, today);

        if (period is null)
        {
            return false;
        }

        current.DepartureDate = null;
        current.ReturnDate = null;
        current.Month = null;
        return true;
    }

    /// <summary>The first past travel period the words name, as it reads in the response; null when none.</summary>
    public static string? FirstPastPeriod(string? text, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var found = new List<(int Index, string Period)>();

        foreach (Match match in Relative.Matches(text))
        {
            if (!IsTrip(text, match) || ResolveRelative(match.Value, today) is not { } resolved)
            {
                continue;
            }

            found.Add((match.Index, resolved));
        }

        foreach (Match match in Year.Matches(text))
        {
            var group = match.Groups["year"];
            var year = int.Parse(group.Value, NumberStyles.None, CultureInfo.InvariantCulture);

            if (year < FirstYear
                || year >= today.Year
                || PriceBefore.IsMatch(text[..match.Index])
                || !IsTrip(text, match))
            {
                continue;
            }

            found.Add((match.Index, group.Value));
        }

        return found.Count == 0 ? null : found.MinBy(hit => hit.Index).Period;
    }

    // Just before a relative period, in its clause: "Cancun was great last month".
    private static readonly Regex PastBefore = new(@"\b(?:was|were)\b[^!?;,.]*$", Options, Timeout);

    private static readonly Regex ClauseStart = new(@"[!?;,.]|\b(?:but|and|now|so|then)\b", Options, Timeout);

    private static bool IsTrip(string text, Match match)
    {
        if (PackagePromptDates.IsHistorical(text, match.Index, match.Index + match.Length)
            || PastAfter.IsMatch(text[(match.Index + match.Length)..]))
        {
            return false;
        }

        var before = text[..match.Index];
        var clause = ClauseStart.Matches(before).LastOrDefault() is { } start ? before[(start.Index + start.Length)..] : before;

        return !PastBefore.IsMatch(clause);
    }

    private static string? ResolveRelative(string words, DateOnly today)
    {
        // "previous month" and "prior month" are "last month".
        var normalized = Regex.Replace(
            Regex.Replace(words.ToLowerInvariant(), @"\s+", " ", Options, Timeout),
            @"^(?:previous|prior) ",
            "last ",
            Options,
            Timeout);

        switch (normalized)
        {
            case "yesterday":
                return today.AddDays(-1).ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

            case "last week":
                {
                    // The Monday-to-Sunday week before this one.
                    var thisMonday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
                    return PackageTripDates.Range(thisMonday.AddDays(-7), thisMonday.AddDays(-1));
                }

            case "last weekend":
                {
                    // The Saturday and Sunday before today (on a weekend, the one before it).
                    var sunday = today.AddDays(-(today.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)today.DayOfWeek));
                    return PackageTripDates.Range(sunday.AddDays(-1), sunday);
                }

            case "last month":
                return new DateOnly(today.Year, today.Month, 1).AddMonths(-1).ToString("MMMM yyyy", CultureInfo.InvariantCulture);

            case "last year":
                return (today.Year - 1).ToString(CultureInfo.InvariantCulture);

            default:
                return null;
        }
    }
}

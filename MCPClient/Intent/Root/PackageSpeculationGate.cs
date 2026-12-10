using System.Text.RegularExpressions;
using MCPClient.API.Intent.Models;

namespace MCPClient.API.Intent.Root;

/// <summary>
/// Spec 0003 C4 rule 0 (rev 6): whether a turn starts speculative package extraction (call B).
/// Pure: no I/O, no model call, no state. A miss only loses the head start; the turn stays correct.
/// </summary>
public static class PackageSpeculationGate
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    private static readonly Regex TripSignal = new(
        string.Join("|",
            // (b1) a month or its 3-letter abbreviation as a whole word; "may" only before a digit or "for"
            @"\b(?:january|february|march|april|june|july|august|september|october|november|december|jan|feb|mar|apr|jun|jul|aug|sep|oct|nov|dec)\b",
            @"\bmay\s+(?:\d|for\b)",
            // (b2) a number followed by night(s), day(s) or week(s)
            @"\d+\s*(?:nights?|days?|weeks?)\b",
            // (b3) a currency amount, or budget/under/cheap next to a number
            @"\$\s*\d",
            @"\busd\s*\d",
            @"\d\s*usd\b",
            @"\b(?:budget|under|cheap)\s+(?:of\s+)?\$?\d",
            @"\d\s*(?:budget|cheap)\b",
            // (b4) a date pattern
            @"\b\d{1,2}/\d{1,2}\b",
            @"\b\d{4}-\d{2}-\d{2}\b",
            @"\b\d{1,2}(?:st|nd|rd|th)\b",
            // (b5) trip words
            @"\b(?:package|packages|vacation|trip|getaway|flight|flights|fly|deal|deals|all inclusive|all-inclusive)\b"),
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        MatchTimeout);

    /// <param name="previousIntent">The session's stored intent from the previous turn, or null for a new session.</param>
    /// <param name="userPrompt">This turn's prompt.</param>
    public static bool ShouldSpeculate(UserIntent? previousIntent, string? userPrompt)
    {
        // (a) the previous turn was a package (or reviews) turn.
        if (previousIntent is UserIntent.Package or UserIntent.PowerReview)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(userPrompt))
        {
            return false;
        }

        // (b) the prompt carries a trip signal.
        try
        {
            return TripSignal.IsMatch(userPrompt.ToLowerInvariant());
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}

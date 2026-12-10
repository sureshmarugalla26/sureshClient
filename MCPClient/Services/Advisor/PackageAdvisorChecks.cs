using System.Globalization;
using System.Text.RegularExpressions;
using MCPClient.API.Services.FollowUp;

namespace MCPClient.API.Services.Advisor;

/// <summary>
/// The checks an advisor reply passes before a guest sees it (spec 0007 section 4.7). A reply that
/// fails any of them is dropped for the deterministic summary. Pure.
/// </summary>
public static class PackageAdvisorChecks
{
    public const int MaxLength = 600;

    /// <summary>The check's word limit; the prompt aims for about 50.</summary>
    public const int MaxWords = 70;

    private static readonly Regex PriceMention = new(
        @"\$\s?\d[\d,]*(\.\d{1,2})?", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>True when the reply is plain, short, quotes only prices it was shown, and names no unshown hotel.</summary>
    public static bool Passes(string? reply, AdvisorInput input) => FailedRule(reply, input) is null;

    /// <summary>
    /// The first rule the reply fails, for the fallback log (<c>check:&lt;rule&gt;</c>): <c>length</c>
    /// (empty or over <see cref="MaxLength"/> characters), <c>words</c> (over <see cref="MaxWords"/>),
    /// <c>markup</c> (<c>*</c>, <c>#</c>, <c>|</c>, <c>&lt;</c>, <c>&gt;</c>, <c>http</c>, <c>www.</c>),
    /// <c>price</c> or <c>hotel</c>. Null when it passes. Never the text itself.
    /// </summary>
    public static string? FailedRule(string? reply, AdvisorInput input) => FailedRule(reply, input, NamesAsWholeWords);

    /// <summary>
    /// <see cref="FailedRule(string?, AdvisorInput)"/> with the hotel-name matcher given. A
    /// <see cref="RegexMatchTimeoutException"/> anywhere in the checks is a failed <c>hotel</c> check:
    /// the reply falls back to the summary, and the turn never fails on it (spec 0007 section 4.7).
    /// </summary>
    public static string? FailedRule(string? reply, AdvisorInput input, Func<string, string, bool> namesHotel)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(namesHotel);

        try
        {
            return Evaluate(reply, input, namesHotel);
        }
        catch (RegexMatchTimeoutException)
        {
            return "hotel";
        }
    }

    private static string? Evaluate(string? reply, AdvisorInput input, Func<string, string, bool> namesHotel)
    {
        if (string.IsNullOrWhiteSpace(reply) || reply.Length > MaxLength)
        {
            return "length";
        }

        if (reply.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length > MaxWords)
        {
            return "words";
        }

        if (reply.IndexOfAny(['*', '#', '|']) >= 0 || PackageParty.HasMarkupOrLink(reply))
        {
            return "markup";
        }

        if (!QuotesOnlyShownPrices(reply, input))
        {
            return "price";
        }

        return input.UnshownHotelNames.Any(name => namesHotel(reply, name)) ? "hotel" : null;
    }

    /// <summary>
    /// Every dollar amount, rounded to whole dollars the way the summary writes prices, is one the
    /// model was shown (the facts' prices and the summary's cheapest), or the guest's own budget said
    /// as a budget: within three words after one of <see cref="BudgetWords"/>. "Under $1,100" is not,
    /// unless $1,100 is the guest's budget.
    /// </summary>
    public static bool QuotesOnlyShownPrices(string reply, AdvisorInput input)
    {
        var allowed = input.AllowedPrices;

        foreach (Match match in PriceMention.Matches(reply))
        {
            var digits = match.Value.TrimStart('$').Replace(",", string.Empty, StringComparison.Ordinal).Trim();

            if (!decimal.TryParse(digits, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
            {
                return false;
            }

            var money = PackageRefinements.Money(amount);

            if (!allowed.Contains(money)
                && !(input.BudgetPrices.Contains(money) && SaidAsABudget(reply, match.Index)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The words that make an amount the guest's budget when they come just before it.</summary>
    public static readonly IReadOnlyList<string> BudgetWords = ["budget", "up to", "under", "within", "below", "less than", "max"];

    private const int BudgetWindow = 3;

    // One of the budget words among the three words just before the amount ("within your $1,450",
    // "your budget of $1,450"); words after it ("$1,450 and within budget") do not count.
    private static bool SaidAsABudget(string reply, int amountAt)
    {
        var before = reply[..amountAt]
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .TakeLast(BudgetWindow)
            .Select(word => word.Trim(',', '.', ';', ':', '!', '?', '(', ')', '"', '\'').ToLowerInvariant());
        var window = $" {string.Join(' ', before)} ";

        return BudgetWords.Any(word => window.Contains($" {word} ", StringComparison.Ordinal));
    }

    /// <summary>No hotel that is in the results but not among the facts given (either name field).</summary>
    public static bool NamesNoUnshownHotel(string reply, AdvisorInput input) =>
        !input.UnshownHotelNames.Any(name => NamesAsWholeWords(reply, name));

    /// <summary>The name in the reply as whole words, any case: "Zilara" is not found in "Zilarafun".</summary>
    public static bool NamesAsWholeWords(string reply, string name) =>
        Regex.IsMatch(
            reply,
            $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));
}

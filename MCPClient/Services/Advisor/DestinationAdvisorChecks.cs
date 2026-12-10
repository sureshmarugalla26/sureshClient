using MCPClient.API.Services.FollowUp;
using MCPClient.API.StateManagement.Chat;

namespace MCPClient.API.Services.Advisor;

/// <summary>
/// The checks the destination advice passes before a guest sees it (spec 0009 section 4.4). A pick that
/// fails is dropped; an intro that fails, or fewer than two picks left, fails the advice, and the caller
/// shows the full destination list. Pure.
/// </summary>
public static class DestinationAdvisorChecks
{
    public const int MaxIntroLength = 200;

    public const int MaxReasonLength = 60;

    public const int MinPicks = 2;

    public const int MaxPicks = 4;

    /// <summary>The reply is not JSON, or has no intro.</summary>
    public const string IntroJsonRule = "intro-json";

    /// <summary>The intro has a digit.</summary>
    public const string IntroDigitRule = "intro-digit";

    /// <summary>The intro has markup or a link.</summary>
    public const string IntroMarkupRule = "intro-markup";

    /// <summary>The intro, as shown (after any repair), is longer than 200 characters.</summary>
    public const string IntroLengthRule = "intro-length";

    /// <summary>The intro does not end with a question and could not be repaired.</summary>
    public const string IntroQuestionRule = "intro-question";

    /// <summary>What a repaired intro ends with (spec 0009 rev 10).</summary>
    public const string RepairQuestion = " Where would you like to go?";

    /// <summary>The failing rule for too few usable picks.</summary>
    public const string PicksRule = "picks";

    private static readonly string[] PartSeparators = [" - ", " / ", " & "];

    /// <summary>The checked advice, or the rule it failed (an <c>intro-…</c> rule or <see cref="PicksRule"/>); never both.</summary>
    public readonly record struct Result(DestinationAdvice? Advice, string? FailedRule);

    /// <summary>
    /// Checks the reply: the intro first (<see cref="CheckIntro"/>: no digits, no markup or link, ends
    /// with "?" - or is repaired to - and at most 200 characters), then each pick (a sold destination after <see cref="Normalise"/>, not a duplicate, and
    /// a usable reason); at most four picks are kept, and fewer than two fail. A missing reply fails <see cref="IntroJsonRule"/>.
    /// </summary>
    public static Result Check(DestinationAdviceReply? reply)
    {
        var (intro, introRule) = CheckIntro(reply?.Intro);

        if (introRule is not null)
        {
            return new Result(null, introRule);
        }

        var picks = new List<DestinationPick>();

        foreach (var pick in reply!.Picks ?? [])
        {
            if (pick is null || Normalise(pick.Destination) is not { } destination)
            {
                continue;
            }

            var reason = pick.Reason?.Trim();

            if (!ReasonPasses(reason)
                || picks.Any(kept => string.Equals(kept.Destination, destination, StringComparison.Ordinal)))
            {
                continue;
            }

            picks.Add(new DestinationPick(destination, reason!));

            if (picks.Count == MaxPicks)
            {
                break;
            }
        }

        return picks.Count < MinPicks
            ? new Result(null, PicksRule)
            : new Result(new DestinationAdvice(intro!, picks), null);
    }

    /// <summary>
    /// The sold destination a model-written name means, or null: equal (any case) to an entry, or equal
    /// to exactly one part of one entry, the entries split on " - ", " / " and " &amp; " and the part
    /// longer than three characters ("punta cana" is "Dominican Republic - Punta Cana"). A part shared
    /// by several entries ("Dominican Republic", "Costa Rica") is ambiguous: null.
    /// </summary>
    public static string? Normalise(string? name)
    {
        var text = name?.Trim();

        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var exact = PackageVocabulary.Destinations.FirstOrDefault(entry => Same(entry, text));

        if (exact is not null)
        {
            return exact;
        }

        var byPart = PackageVocabulary.Destinations
            .Where(entry => entry
                .Split(PartSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(part => part.Length > 3 && Same(part, text)))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return byPart.Count == 1 ? byPart[0] : null;
    }

    /// <summary>
    /// The intro a guest may see, or the rule it fails, in this order: <see cref="IntroJsonRule"/> (none),
    /// <see cref="IntroMarkupRule"/>, <see cref="IntroDigitRule"/>, then the question and the length. When the
    /// only fault is the missing closing "?", trailing <c>, ; : -</c> and spaces are trimmed, the sentence is ended
    /// with "." (a trailing "!" becomes ".") and
    /// <see cref="RepairQuestion"/> is appended; the intro as shown must be at most 200 characters, else
    /// <see cref="IntroLengthRule"/>.
    /// </summary>
    public static (string? Intro, string? FailedRule) CheckIntro(string? intro)
    {
        var text = intro?.Trim();

        if (string.IsNullOrEmpty(text))
        {
            return (null, IntroJsonRule);
        }

        if (PackageParty.HasMarkupOrLink(text))
        {
            return (null, IntroMarkupRule);
        }

        if (text.Any(char.IsDigit))
        {
            return (null, IntroDigitRule);
        }

        var shown = text.EndsWith('?') ? text : Repair(text);

        if (shown is null)
        {
            return (null, IntroQuestionRule);
        }

        return shown.Length <= MaxIntroLength ? (shown, null) : (null, IntroLengthRule);
    }

    // "Great choice!" -> "Great choice. Where would you like to go?"; "Lovely," -> "Lovely. Where would you like to go?".
    // Trailing , ; : - and spaces go first, then a trailing "!" becomes "." (or "." is added).
    private static string? Repair(string text)
    {
        var sentence = text.TrimEnd(',', ';', ':', '-', ' ').TrimEnd('!').TrimEnd();

        if (sentence.Length == 0)
        {
            return null;
        }

        if (!sentence.EndsWith('.'))
        {
            sentence += ".";
        }

        return sentence + RepairQuestion;
    }

    /// <summary>A reason a guest may see: present, at most 60 characters, no digits, none of <c>$ % °</c>, no markup or link.</summary>
    public static bool ReasonPasses(string? reason) =>
        !string.IsNullOrEmpty(reason)
        && reason.Length <= MaxReasonLength
        && !reason.Any(char.IsDigit)
        && reason.IndexOfAny(['$', '%', '°']) < 0
        && !PackageParty.HasMarkupOrLink(reason);

    private static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

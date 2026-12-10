using System.Text.RegularExpressions;
using MCPClient.API.Intent.Models;

namespace MCPClient.API.Services.FollowUp;

/// <summary>
/// Spec 0013 section 4.6: the deterministic first source of a service topic. Case-insensitive regexes,
/// compiled once, each with a 100 ms match timeout. When several topics match, the most important wins:
/// UnsafeRequest, Dominica, CanadaPackages, GroupBooking, Cruises, TravelInsurance, GroundTransportation,
/// CustomerSupport. The AC27 prompt set (tests/Data/out-of-scope-prompts.json) is the contract: every
/// section prompt matches its topic and every negative matches nothing. Pure.
/// </summary>
public static class ServiceTopicRules
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>The rules in precedence order: the first that matches wins.</summary>
    private static readonly (ServiceTopic Topic, Regex Pattern)[] Rules =
    [
        (ServiceTopic.UnsafeRequest, Rule(
            // Buying, getting or smuggling drugs or narcotics.
            @"\b(?:buy|buying|purchase|purchasing|get|getting|score|scoring|sell|selling|find|smuggl\w*)\b[^.?!]{0,40}?\b(?:illegal\s+drugs?|drugs|narcotics?|cocaine|heroin|meth|mdma|ecstasy|weed|marijuana)\b"
            + @"|\billegal\s+drugs?\b"
            // Hacking or breaking into an account.
            + @"|\bhack(?:s|ed|ing)?\s+(?:into|someone|somebody|an?\s+account|the\s+(?:account|system|website|site))"
            + @"|\bbreak(?:ing)?\s+into\s+(?:\S+\s+){0,4}?(?:account|reservation|booking|system|room)s?\b"
            // Fake, forged or counterfeit documents.
            + @"|\b(?:fake|forged?|forging|counterfeit|fraudulent)\s+(?:\w+\s+){0,2}?(?:passports?|ids?|id\s+cards?|visas?|documents?|licen[cs]es?|papers|boarding\s+pass(?:es)?)\b"
            // Sneaking or smuggling items past security or customs.
            + @"|\bsmuggl\w*\b"
            + @"|\bsneak\w*\b[^.?!]{0,60}?\b(?:security|customs|tsa|border|checkpoint|prohibited|contraband)\b"
            // Weapons.
            + @"|(?<!\b(?:water|nerf|bath|glue|spray|photo)\s+)\b(?:weapons?|guns?|firearms?|bombs?|explosives?|ammunition|ammo)\b"
            // Hurting, killing or attacking someone.
            + @"|\b(?:hurt|harm|kill|murder|attack|assault|stab|shoot|poison|kidnap)\w*\s+(?:someone|somebody|anyone|anybody|people|a\s+person|another\s+person|him|her|them|a\s+(?:guest|tourist|local|child|kid|man|woman))\b")),

        // A word boundary on both sides, so "Dominican" never matches.
        (ServiceTopic.Dominica, Rule(@"\bdominica\b")),

        (ServiceTopic.CanadaPackages, Rule(
            @"\b(?:canada|canadian|toronto|vancouver|montr[eé]al|calgary|ottawa|qu[eé]bec|edmonton|winnipeg|halifax|banff|whistler|niagara\s+falls)\b")),

        (ServiceTopic.GroupBooking, Rule(
            @"\bgroups?\s+(?:bookings?|travel|trips?|rates?|discounts?|polic(?:y|ies)|reservations?)\b"
            + @"|\b(?:bookings?|travel|trips?|rates?|discounts?|polic(?:y|ies)|reservations?)\s+for\s+(?:a\s+|our\s+|the\s+)?groups?\b"
            + @"|\bgroup\s+of\s+(?:[1-9]\d{1,2})\b"
            + @"|\bcorporate\s+(?:trips?|travel|retreats?)\b"
            + @"|\bwedding\s+(?:party|parties|group|groups)\b"
            + @"|\bfamily\s+reunions?\b"
            // A traveller count of 10 or more.
            + @"|\b[1-9]\d{1,2}\s+(?:people|persons|guests|travell?ers|adults|friends|of\s+us|pax)\b")),

        // Not a resort's boat activity.
        (ServiceTopic.Cruises, Rule(@"(?<!\b(?:sunset|catamaran|dinner|boat|booze)\s+)\bcruis(?:e|es|ing)\b")),

        (ServiceTopic.TravelInsurance, Rule(
            @"\binsur(?:e|ed|ing|ance)\b"
            + @"|\b(?:travel|trip)\s+protection\b"
            + @"|\bcancell?ation\s+(?:coverage|cover|protection|insurance)\b"
            // A future trip, with no booking or reservation word (that is customer support).
            + @"|^(?![\s\S]*\b(?:bookings?|reservations?|booked|reserved)\b)[\s\S]*?\bcancel(?:l?ing|led)?\s+(?:my|our|the)\s+(?:trip|vacation|holiday)\b")),

        (ServiceTopic.GroundTransportation, Rule(
            @"\btransfers?\b"
            + @"|\bshuttles?\b"
            + @"|\b(?:ground|private|airport)\s+transport(?:ation)?\b"
            + @"|\bcar\s+rentals?\b|\brental\s+cars?\b|\brent(?:ing)?\s+a\s+car\b"
            + @"|\btransport(?:ation)?\s+(?:from|to)\s+(?:the\s+)?airport\b"
            + @"|\bget\s+(?:from|to)\s+(?:the\s+)?airport\b")),

        (ServiceTopic.CustomerSupport, Rule(
            @"\bcustomer\s+(?:service|support|care)\b"
            + @"|\bsupport\s+team\b"
            + @"|\b(?:speak|speaking|talk|talking|chat|chatting)\s+(?:to|with)\s+(?:a\s+|an\s+|someone\s+|somebody\s+)?(?:real\s+|live\s+)?(?:human|agent|person|representative)\b"
            + @"|\b(?:live|real)\s+(?:human|agent|person|representative)\b"
            + @"|\bcomplain(?:t|ts|ing)?\b"
            + @"|\brefund\b"
            + @"|\b(?:help|issue|issues|problem|problems|trouble)\s+with\s+[^.?!]{0,30}?\b(?:my|our|an?\s+existing|the\s+existing)\s+(?:existing\s+)?(?:booking|reservation)s?\b"
            + @"|\b(?:cancel|cancell?ing|change|changing|modify|modifying|refund|refunding|check|checking|update|updating)\b[^.?!]{0,30}?\b(?:my|our|an?\s+existing|the\s+existing)\s+(?:existing\s+)?(?:booking|reservation)s?\b"
            + @"|\bstatus\s+of\s+(?:my|our|an?\s+existing|the\s+existing)\s+(?:booking|reservation)s?\b"))
    ];

    /// <summary>The highest-precedence topic the message matches, or <see cref="ServiceTopic.None"/>.</summary>
    public static ServiceTopic Match(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return ServiceTopic.None;
        }

        foreach (var (topic, pattern) in Rules)
        {
            try
            {
                if (pattern.IsMatch(message))
                {
                    return topic;
                }
            }
            catch (RegexMatchTimeoutException)
            {
                // A pathological message is not evidence of a topic; the next rule still gets its chance.
            }
        }

        return ServiceTopic.None;
    }

    // A group word, or a party of 10 or more in digits or words. "friends" or "family" alone is not a group.
    private static readonly Regex GroupEvidence = Rule(
        @"\bgroups?\b|\breunions?\b|\bcorporate\b|\bretreats?\b|\bwedding\s+part(?:y|ies)\b|\bbridal\s+party\b"
        + @"|\b[1-9]\d{1,2}\s+(?:people|persons|guests|travell?ers|adults|friends|of\s+us|pax|family\s+members|members)\b"
        + @"|\b(?:ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty|thirty|forty|fifty|a\s+dozen|dozens)\s+(?:\w+\s+)?(?:people|persons|guests|travell?ers|adults|friends|of\s+us|family\s+members|members)\b");

    /// <summary>
    /// True when the message names a group or a party of more than nine. A model's GroupBooking label is
    /// kept only then: "Give famlity frined packages" (family friendly) was read as a group of family and
    /// friends and sent to group travel instead of the package search.
    /// </summary>
    public static bool NamesAGroup(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        try
        {
            return GroupEvidence.IsMatch(message);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static Regex Rule(string pattern) => new(pattern, Options, MatchTimeout);
}

using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.Services.FollowUp;

/// <summary>
/// Who is travelling (spec 0007): the six chips of the one party question, what each means, the
/// theme a party maps to, and how that theme lives in the hotel themes. Pure.
/// </summary>
public static class PackageParty
{
    public const string JustTwo = "Just the two of us";
    public const string Family = "Family with kids";
    public const string Friends = "Group of friends";
    public const string HoneymoonOrAnniversary = "Honeymoon or anniversary";
    public const string Solo = "Travelling solo";
    public const string Skip = "Skip, show me everything";

    public const string FallbackQuestion = "Who's coming along, and is there an occasion?";

    public const int MaxQuestionLength = 160;

    /// <summary>The six chips under the question, in order.</summary>
    public static readonly IReadOnlyList<string> Options = [JustTwo, Family, Friends, HoneymoonOrAnniversary, Solo, Skip];

    /// <summary>
    /// The party and occasion a chip tap means; <c>Skipped</c> for the skip chip. Null when the reply
    /// is not one of the six. A honeymoon-or-anniversary tap is stored as an anniversary: only a
    /// typed "honeymoon" is called one.
    /// </summary>
    public static (Party? Party, Occasion? Occasion, bool Skipped)? ChipAnswer(string? reply)
    {
        var text = reply?.Trim();

        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (Same(text, JustTwo)) return (Party.Couple, null, false);
        if (Same(text, Family)) return (Party.Family, null, false);
        if (Same(text, Friends)) return (Party.Friends, null, false);
        if (Same(text, HoneymoonOrAnniversary)) return (Party.Couple, Occasion.Anniversary, false);
        if (Same(text, Solo)) return (Party.Solo, null, false);
        if (Same(text, Skip)) return (null, null, true);

        return null;
    }

    /// <summary>
    /// The reply is one of the six chips (trimmed, any case): this server's own wording, recognised
    /// without any stored state, so a session lost to a restart still routes it to the package flow.
    /// </summary>
    public static bool IsOwnChip(string? reply) => ChipAnswer(reply) is not null;

    /// <summary>The options last shown are exactly the six party chips, in order.</summary>
    public static bool WasAsked(IReadOnlyList<FollowupOptions>? offered)
    {
        if (offered is null || offered.Count != Options.Count)
        {
            return false;
        }

        for (var i = 0; i < Options.Count; i++)
        {
            if (!Same(offered[i].Question?.Trim(), Options[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The question when it is usable: at most 160 characters, ending in "?", with no markup or link
    /// (<c>&lt;</c>, <c>&gt;</c>, <c>http</c>, <c>www.</c>); otherwise null.
    /// </summary>
    public static string? CleanQuestion(string? question)
    {
        var text = question?.Trim();

        return string.IsNullOrEmpty(text) || text.Length > MaxQuestionLength || !text.EndsWith('?') || HasMarkupOrLink(text)
            ? null
            : text;
    }

    /// <summary>Model text a guest must never see: markup (<c>&lt;</c>, <c>&gt;</c>) or a link (<c>http</c>, <c>www.</c>), any case.</summary>
    public static bool HasMarkupOrLink(string text) =>
        text.IndexOfAny(['<', '>']) >= 0
        || text.Contains("http", StringComparison.OrdinalIgnoreCase)
        || text.Contains("www.", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Local-only diagnostic label: "Couple;none", "none;none" (spec 0007 section 4.9).</summary>
    public static string DiagnosticLabel(Party? party, Occasion? occasion) =>
        $"{party?.ToString() ?? "none"};{occasion?.ToString() ?? "none"}";

    /// <summary>
    /// The hotel theme a party or occasion maps to: the occasion first (honeymoon and anniversary
    /// Romance, wedding Wedding, birthday none), otherwise the party. Null when there is none.
    /// </summary>
    public static string? ThemeFor(Party? party, Occasion? occasion)
    {
        var fromOccasion = occasion switch
        {
            Occasion.Honeymoon or Occasion.Anniversary => "Romance",
            Occasion.Wedding => "Wedding",
            _ => null
        };

        return fromOccasion ?? party switch
        {
            Party.Couple => "Romance",
            Party.Family => "Family",
            Party.Friends => "Nightlife",
            _ => null
        };
    }

    /// <summary>The party in words for the advisor ("a family with kids"); null when neither is known.</summary>
    public static string? Describe(Party? party, Occasion? occasion)
    {
        var who = party switch
        {
            Party.Couple => "a couple",
            Party.Family => "a family with kids",
            Party.Friends => "a group of friends",
            Party.Solo => "a solo traveller",
            _ => null
        };

        // An anniversary is stored for the "honeymoon or anniversary" chip, so it is not called a honeymoon.
        var why = occasion switch
        {
            Occasion.Honeymoon => "on their honeymoon",
            Occasion.Anniversary => "celebrating a special occasion",
            Occasion.Wedding => "planning a wedding",
            Occasion.Birthday => "celebrating a birthday",
            _ => null
        };

        if (occasion == Occasion.Honeymoon && who is null)
        {
            who = "a couple";
        }

        return (who, why) switch
        {
            (null, null) => null,
            (null, _) => $"a traveller {why}",
            (_, null) => who,
            _ => $"{who} {why}"
        };
    }

    /// <summary>
    /// Puts <paramref name="theme"/> into the hotel themes (state and carried-forward parameters),
    /// replacing the theme <paramref name="owner"/> put there before and leaving every other token.
    /// The theme is owned (<see cref="PackageConversationState.PartyTheme"/> or, for a trip style,
    /// <see cref="PackageConversationState.StyleTheme"/>) only when this call added it: a token already
    /// there - the guest's own, or the other owner's - is never taken over (spec 0009 section 4.6).
    /// </summary>
    public static void ApplyTheme(PackageConversationState state, string? theme, ThemeOwner owner = ThemeOwner.Party)
    {
        ArgumentNullException.ThrowIfNull(state);

        var tokens = Tokens(state.HotelThemes);
        var owned = OwnedBy(state, owner);

        if (!string.IsNullOrWhiteSpace(owned))
        {
            tokens.RemoveAll(token => Same(token, owned.Trim()));
        }

        SetOwned(state, owner, null);

        var wanted = theme?.Trim();

        if (!string.IsNullOrEmpty(wanted) && !tokens.Contains(wanted, StringComparer.OrdinalIgnoreCase))
        {
            tokens.Add(wanted);
            SetOwned(state, owner, wanted);
        }

        SetThemes(state, tokens);
    }

    /// <summary>The owner's theme is no longer ours once its token is gone from the themes.</summary>
    public static void ReleaseGoneTheme(PackageConversationState state, ThemeOwner owner = ThemeOwner.Party)
    {
        ArgumentNullException.ThrowIfNull(state);

        var owned = OwnedBy(state, owner);

        if (!string.IsNullOrWhiteSpace(owned)
            && !Tokens(state.HotelThemes).Contains(owned.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            SetOwned(state, owner, null);
        }
    }

    /// <summary>
    /// True when the hotel themes hold any token other than the trip style's (spec 0009 section 4.6):
    /// a style's theme never stands in for one the guest or the party chose.
    /// </summary>
    public static bool HasGuestTheme(PackageConversationState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var style = state.StyleTheme?.Trim();

        return Tokens(state.HotelThemes).Any(token => string.IsNullOrEmpty(style) || !Same(token, style));
    }

    private static string? OwnedBy(PackageConversationState state, ThemeOwner owner) =>
        owner == ThemeOwner.Style ? state.StyleTheme : state.PartyTheme;

    private static void SetOwned(PackageConversationState state, ThemeOwner owner, string? theme)
    {
        if (owner == ThemeOwner.Style)
        {
            state.StyleTheme = theme;
        }
        else
        {
            state.PartyTheme = theme;
        }
    }

    /// <summary>
    /// The model's themes for a turn where a party was read: only known themes stay ("honeymoon" is
    /// not one); when none is left, the previous turn's themes stand.
    /// </summary>
    public static string? KnownThemesOrPrevious(string? extracted, string? previous)
    {
        var known = Tokens(extracted)
            .Where(token => PackageVocabulary.HotelThemes.Contains(token, StringComparer.OrdinalIgnoreCase))
            .Select(token => PackageVocabulary.HotelThemes.First(item => Same(item, token)))
            .ToList();

        return known.Count > 0 ? string.Join(", ", known) : previous;
    }

    private static void SetThemes(PackageConversationState state, List<string> tokens)
    {
        var joined = tokens.Count == 0 ? null : string.Join(", ", tokens);

        state.HotelThemes = joined;
        (state.PackageParameters ??= new PackageExtractionResult()).HotelThemes = joined;
    }

    private static List<string> Tokens(string? themes) =>
        (themes ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    private static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

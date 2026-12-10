using MCPClient.API.StateManagement.Chat;

namespace MCPClient.API.Services.FollowUp;

/// <summary>
/// The chips around the destination advice (spec 0009 sections 4.2, 4.5 and 4.6): "Help me choose",
/// "See all", the trip styles and the theme each maps to, and what a tapped chip means. A chip is read
/// only when it was offered last turn, matched exactly (any case). Pure.
/// </summary>
public static class DestinationChoices
{
    public const string HelpMeChoose = "Help me choose";

    public const string StyleQuestion = "What kind of trip are you dreaming of?";

    public const string NotSureYet = "Not sure yet";

    /// <summary>"See all 24 destinations", the count taken from the sold destinations.</summary>
    public static readonly string SeeAll = $"See all {PackageVocabulary.Destinations.Count} destinations";

    /// <summary>The trip styles offered under "Help me choose", in order.</summary>
    public static readonly IReadOnlyList<string> Styles =
        ["Beach & relax", "Adventure", "Culture & food", "Nightlife", "Romantic getaway", NotSureYet];

    public enum Kind
    {
        None,
        HelpMeChoose,
        SeeAll,
        Style,
        Pick
    }

    /// <summary>What a reply means; <see cref="Name"/> is the style or the destination for <see cref="Kind.Style"/> and <see cref="Kind.Pick"/>.</summary>
    public readonly record struct Choice(Kind Kind, string? Name)
    {
        public static readonly Choice None = new(Kind.None, null);
    }

    /// <summary>
    /// The hotel theme a trip style adds: Beach &amp; relax On the Beach, Culture &amp; food Culture,
    /// Nightlife Nightlife, Romantic getaway Romance; none for Adventure, "Not sure yet" or anything else.
    /// </summary>
    public static string? ThemeFor(string? style) => style?.Trim() switch
    {
        { } s when Same(s, "Beach & relax") => "On the Beach",
        { } s when Same(s, "Culture & food") => "Culture",
        { } s when Same(s, "Nightlife") => "Nightlife",
        { } s when Same(s, "Romantic getaway") => "Romance",
        _ => null
    };

    /// <summary>
    /// What <paramref name="reply"/> means, given the options offered last turn: "Help me choose" and
    /// "See all" when offered; a style only when the offered set is the style list (so "Nightlife"
    /// from a themes list is not one); otherwise a pick when the reply is an offered option of an
    /// advice turn (its options include "Help me choose" or "See all"; after the style question only
    /// "See all", spec 0009 rev 12). Those three are matched before a pick.
    /// </summary>
    public static Choice Recognise(string? reply, IReadOnlyList<FollowupOptions>? offered)
    {
        var text = reply?.Trim();
        var options = (offered ?? [])
            .Select(option => option.Question?.Trim())
            .Where(option => !string.IsNullOrEmpty(option))
            .Select(option => option!)
            .ToList();

        if (string.IsNullOrEmpty(text) || !options.Contains(text, StringComparer.OrdinalIgnoreCase))
        {
            return Choice.None;
        }

        if (Same(text, HelpMeChoose))
        {
            return new Choice(Kind.HelpMeChoose, null);
        }

        if (Same(text, SeeAll))
        {
            return new Choice(Kind.SeeAll, null);
        }

        if (IsStyleList(options) && Styles.FirstOrDefault(style => Same(style, text)) is { } style)
        {
            return new Choice(Kind.Style, style);
        }

        if (options.Contains(HelpMeChoose, StringComparer.OrdinalIgnoreCase)
            || options.Contains(SeeAll, StringComparer.OrdinalIgnoreCase))
        {
            var destination = PackageVocabulary.Destinations.FirstOrDefault(name => Same(name, text)) ?? text;

            return new Choice(Kind.Pick, destination);
        }

        return Choice.None;
    }

    // Exactly the six styles: what "Help me choose" offers, and nothing else does.
    private static bool IsStyleList(IReadOnlyList<string> options) =>
        options.Count == Styles.Count
        && Styles.All(style => options.Contains(style, StringComparer.OrdinalIgnoreCase));

    private static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

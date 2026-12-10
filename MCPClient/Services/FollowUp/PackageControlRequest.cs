using MCPClient.API.StateManagement.Chat;

namespace MCPClient.API.Services.FollowUp;

/// <summary>
/// The front end asks for a control by code ("Select Price" sends PR, "Pick Dates" sends TD). The
/// answer is that control, with the question it answers and its quick-picks: fixed, so no model call
/// guesses it and nothing is searched until the user picks. Pure.
/// </summary>
public static class PackageControlRequest
{
    public sealed record Control(string Question, IReadOnlyList<string> Options, string Field);

    public const string PriceQuestion = "What's your budget per person?";
    public const string DatesQuestion = "When would you like to travel?";
    public const string NightsQuestion = "How many nights would you like to stay?";
    public const string DestinationQuestion = "Where would you like to escape to?";
    public const string ThemesQuestion = "What kind of trip are you in the mood for?";
    public const string AmenitiesQuestion = "Which amenities matter most to you?";
    public const string ActivitiesQuestion = "What experiences interest you most?";

    /// <summary>
    /// True when the message names one of the control's own values - "Cancun" with TDS, "Adults Only"
    /// with TH, "7 Nights" with PD - so it is that control's answer, not a request to show it. The
    /// front end attaches the code to such words ("cancun" is one of its Destinations aliases), and
    /// answering them with the list again looped.
    /// </summary>
    public static bool MessageAnswers(string? suggestionCd, string? message)
    {
        var text = message?.Trim();

        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        return suggestionCd?.Trim().ToUpperInvariant() switch
        {
            FollowUpComponentCodes.Destinations => PackageVocabulary.Destinations.Any(d => NamesPlace(text, d)),
            FollowUpComponentCodes.Themes => Names(text, PackageVocabulary.HotelThemes),
            FollowUpComponentCodes.Amenities => Names(text, PackageVocabulary.Amenities),
            FollowUpComponentCodes.Activities => Names(text, PackageVocabulary.Activities),
            FollowUpComponentCodes.Nights => System.Text.RegularExpressions.Regex.IsMatch(text, @"\b\d+\s*nights?\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100)),
            FollowUpComponentCodes.Price => text.Contains('$') || System.Text.RegularExpressions.Regex.IsMatch(text, @"\d{3,}", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(100)),
            FollowUpComponentCodes.TravelDates => System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.MonthNames
                .Where(month => month.Length > 0)
                .Any(month => text.Contains(month, StringComparison.OrdinalIgnoreCase)),
            _ => false
        };
    }

    private static bool Names(string text, IReadOnlyList<string> values) =>
        values.Any(value => text.Contains(value, StringComparison.OrdinalIgnoreCase));

    // "Cancun", or a part of "Dominican Republic - Punta Cana" such as "Punta Cana".
    private static bool NamesPlace(string text, string destination) =>
        text.Contains(destination, StringComparison.OrdinalIgnoreCase)
        || destination.Split([" - ", " / ", " & "], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(part => part.Length > 3 && text.Contains(part, StringComparison.OrdinalIgnoreCase));

    /// <summary>The control for <paramref name="suggestionCd"/>, or null for a code this server does not answer.</summary>
    public static Control? For(string? suggestionCd, IReadOnlyList<string> monthQuickPicks)
    {
        ArgumentNullException.ThrowIfNull(monthQuickPicks);

        return suggestionCd?.Trim().ToUpperInvariant() switch
        {
            FollowUpComponentCodes.Price => new(PriceQuestion, PackageVocabulary.PriceBands, FollowUpFields.Price),
            FollowUpComponentCodes.TravelDates => new(DatesQuestion, monthQuickPicks, FollowUpFields.TravelDate),
            FollowUpComponentCodes.Nights => new(NightsQuestion, PackageVocabulary.Nights, FollowUpFields.Nights),
            FollowUpComponentCodes.Destinations => new(DestinationQuestion, PackageVocabulary.Destinations, FollowUpFields.Destination),
            FollowUpComponentCodes.Themes => new(ThemesQuestion, PackageVocabulary.HotelThemes, FollowUpFields.Themes),
            FollowUpComponentCodes.Amenities => new(AmenitiesQuestion, PackageVocabulary.Amenities, FollowUpFields.Amenities),
            FollowUpComponentCodes.Activities => new(ActivitiesQuestion, PackageVocabulary.Activities, FollowUpFields.Activities),
            _ => null
        };
    }
}

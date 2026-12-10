namespace MCPClient.API.StateManagement.Chat;

/// <summary>
/// Call C's <c>field</c> values (spec 0005 E17): what its follow-up question asks for. Internal to
/// the server; never on the wire. Same deliberate PascalCase deviation from Constants.cs's
/// SCREAMING_SNAKE as <see cref="FollowUpComponentCodes"/>.
/// </summary>
public static class FollowUpFields
{
    public const string Destination = "destination";
    public const string TravelDate = "travelDate";
    public const string Nights = "nights";
    public const string Other = "other";

    // Asked only when the front end requests the control by code (never by call C).
    public const string Price = "price";
    public const string Themes = "themes";
    public const string Amenities = "amenities";
    public const string Activities = "activities";

    /// <summary>True for the values above (trimmed, OrdinalIgnoreCase); false for null, blank or anything else.</summary>
    public static bool IsRecognised(string? field)
    {
        if (string.IsNullOrWhiteSpace(field))
        {
            return false;
        }

        var value = field.Trim();

        return string.Equals(value, Destination, StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, TravelDate, StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, Nights, StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, Other, StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, Price, StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, Themes, StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, Amenities, StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, Activities, StringComparison.OrdinalIgnoreCase);
    }
}

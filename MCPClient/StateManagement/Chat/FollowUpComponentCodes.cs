namespace MCPClient.API.StateManagement.Chat;

/// <summary>
/// The front end's widget vocabulary, mirrored (spec 0005 E10). PascalCase here is a deliberate
/// deviation from Constants.cs's SCREAMING_SNAKE: this class mirrors the front end's vocabulary and
/// lives with the MCPClient type that uses it.
/// Known to the front end and not emitted: HC, CP, RS, RadioButton. PR/Price, TH, AT and AM answer the
/// front end's own requests for those controls (see <c>PackageControlRequest</c>).
/// </summary>
public static class FollowUpComponentCodes
{
    // suggestionCd
    public const string Destinations = "TDS";
    public const string TravelDates = "TD";
    public const string Nights = "PD";
    public const string Price = "PR";
    public const string Themes = "TH";
    public const string Amenities = "AM";
    public const string Activities = "AT";

    // componentType
    public const string List = "List";
    public const string TravelDate = "TravelDate";
    public const string PriceRange = "Price";
}

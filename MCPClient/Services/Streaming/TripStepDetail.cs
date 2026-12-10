namespace MCPClient.API.Services.Streaming;

/// <summary>
/// The <c>tripDetails</c> step's completion detail: the trip values understood so far, as the
/// extractor stored them, and what is still missing. No other field may be added without a spec
/// change (spec 0002 §4.1); a reflection test pins the property set.
/// </summary>
public sealed record TripStepDetail(
    string? DestinationName,
    string? DestinationCode,
    string? OriginName,
    string? OriginCode,
    string? Month,
    string? DepartureDate,
    string? ReturnDate,
    string? Nights,
    string? MinPrice,
    string? MaxPrice,
    string? MinRating,
    string? MaxRating,
    string? HotelName,
    string? Themes,
    string? Amenities,
    string? Activities,
    IReadOnlyList<string> Missing,
    bool NeedsMoreDetails) : ChatStepDetail;

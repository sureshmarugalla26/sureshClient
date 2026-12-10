
using MCPClient.API.Intent.Root;
using MCPClient.API.StateManagement.Chat;
namespace MCPClient.API.StateManagement.Models;


public class PackageConversationState
{
    public string? SessionId { get; set; }

    public string? Origin { get; set; }
    public string? Destination { get; set; }

    public string? OriginCode { get; set; }
    public string? DestinationCode { get; set; }

    /// <summary>
    /// Spec 0014 section 4.2: a code this turn's trip request named ("Cancun from Atlanta"), for the
    /// session to adopt; null on every other turn.
    /// </summary>
    public string? ResolvedOrigin { get; set; }

    public string? Month { get; set; }

    public string? DepartureDate { get; set; }
    public string? ReturnDate { get; set; }

    public string? MinPrice { get; set; }
    public string? MaxPrice { get; set; }

    public string? MinHotelRating { get; set; }
    public string? MaxHotelRating { get; set; }

    public string? HotelThemes { get; set; }
    public string? Amenities { get; set; }
    public string? Activities { get; set; }

    public string? Nights { get; set; }
    public string? HotelName { get; set; }

    public string? Restaurants { get; set; }

    public string? ExcludedDestinations { get; set; }
    public string? ExcludedThemes { get; set; }
    public string? ExcludedAmenities { get; set; }
    public string? ExcludedActivities { get; set; }
    public string? ExcludedHotelNames { get; set; }
    public string? ExcludedNights { get; set; }
    public string? ExcludedOrigins { get; set; }

    public PackageConversationMode Mode { get; set; }

    public int FilledArguments { get; set; }

    public PackageExtractionResult PackageParameters { get; set; } = new();


    public List<string> MissingArguments { get; set; } = [];

    public string? FollowUpQuestion { get; set; }

    public bool ReadyForMcp { get; set; }

    /// <summary>This turn left the travel dates unusable (cleared, never searched): ask for them.</summary>
    public bool NeedsTravelDates { get; set; }

    /// <summary>This turn's date that had already passed (and was dropped), so the question can say so.</summary>
    public DateOnly? PastTravelDate { get; set; }

    /// <summary>This turn's return date, when the whole range had already passed, so the question can name both ends.</summary>
    public DateOnly? PastTravelReturnDate { get; set; }

    /// <summary>This turn's month (its first day) that had already passed (and was dropped), so the question can say so.</summary>
    public DateOnly? PastTravelMonth { get; set; }

    /// <summary>
    /// This turn's question about the dates it was given, when no past-date question applies: a typed
    /// date that reads two ways ("Which date did you mean: …?") or a period beyond the booking window.
    /// </summary>
    public string? TravelDateClarification { get; set; }

    /// <summary>This turn asked for a destination we do not sell ("Goa"): offer the trending ones, search nothing.</summary>
    public bool UnsupportedDestination { get; set; }


    // public List<FollowupOptions> FollowupOptions { get; set; } = [];
    public List<string> FollowupOptions { get; set; } = [];

    public string? Assistant { get; set; }

    // Spec 0007: who is travelling. In memory only, like the rest of the session.
    public Party? Party { get; set; }

    public Occasion? Occasion { get; set; }

    /// <summary>The party question has been put to the guest (asked once per conversation).</summary>
    public bool PartyAsked { get; set; }

    /// <summary>The theme the party put into <see cref="HotelThemes"/>; null when the guest or a facet chose it.</summary>
    public string? PartyTheme { get; set; }

    /// <summary>A package turn has gone ahead to the search.</summary>
    public bool PackageSearched { get; set; }

    /// <summary>This turn's question in Shelly's words, from this turn's read only.</summary>
    public string? PartyQuestion { get; set; }

    // Spec 0009: the trip style picked under "Help me choose".

    /// <summary>The trip style the guest picked while no destination is known; cleared once one is.</summary>
    public string? DestinationStyle { get; set; }

    /// <summary>The theme a trip style put into <see cref="HotelThemes"/>; null when the guest, a facet or the party chose it.</summary>
    public string? StyleTheme { get; set; }

    public int OutputTokenCount { get; }

    // CUSTOM: Renamed.
    /// <summary>
    /// The number of tokens in the request message input, spanning all message content items.
    /// </summary>
    public int InputTokenCount { get; }

}
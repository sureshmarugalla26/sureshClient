using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModelDataService
{
    public sealed class ResortInfo
    {
        [JsonPropertyName("productID")]
        public string? ProductId { get; set; }

        [JsonPropertyName("hotelCode")]
        public string? HotelCode { get; set; }

        [JsonPropertyName("destCode")]
        public string? DestinationCode { get; set; }

        [JsonPropertyName("hotel address")]
        public string? Address { get; set; }

        [JsonPropertyName("rating")]
        public string? HotelRating { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("hotel Name")]
        public string? HotelName { get; set; }

        [JsonPropertyName("hotel details")]
        public HotelDetails? HotelDetails { get; set; }

        [JsonPropertyName("hotel amenities")]
        public ResortAmenities? Amenities { get; set; }

        [JsonPropertyName("hotel dinings")]
        public ResortDining? Dining { get; set; }

        [JsonPropertyName("hotel activities")]
        public ResortActivities? Activities { get; set; }

        [JsonPropertyName("hotel rooms")]
        public ResortRooms? Rooms { get; set; }

        [JsonPropertyName("hotel themes")]
        public string? Themes { get; set; }

        [JsonPropertyName("hotel currentpromotions")]
        public ResortCurrentPromotions? CurrentPromotions { get; set; }

        [JsonPropertyName("aboutHotel")]
        public string? AboutHotel { get; set; }

        [JsonPropertyName("petPolocy")]
        public List<PetPolicyItem> PetPolicy { get; set; } = [];

        [JsonPropertyName("hotelReviewResponse")]
        public HotelReviewResponse? ReviewDetails { get; set; }
    }

    // ============================================================
    // PET POLICY
    // ============================================================

    public sealed class PetPolicyItem
    {
        [JsonPropertyName("polocyCatogory")]
        public string? PolicyCategory { get; set; }

        [JsonPropertyName("polocy")]
        public string? Policy { get; set; }
    }

    // ============================================================
    // HOTEL DETAILS
    // ============================================================

    public sealed class HotelDetails
    {
        [JsonPropertyName("hotel location")]
        public string? Location { get; set; }

        [JsonPropertyName("hotel transportation")]
        public string? Transportation { get; set; }

        [JsonPropertyName("property information")]
        public string? PropertyInformation { get; set; }

        [JsonPropertyName("hotel fees may apply")]
        public string? FeesMayApply { get; set; }

        [JsonPropertyName("hotel policies")]
        public string? Policies { get; set; }

        [JsonPropertyName("hotel advisories")]
        public string? Advisories { get; set; }
    }

    // ============================================================
    // HOTEL AMENITIES
    // ============================================================

    public sealed class ResortAmenities
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement> Amenities { get; set; } = [];
    }

    // ============================================================
    // HOTEL DINING
    // ============================================================

    public sealed class ResortDining
    {
        [JsonPropertyName("OnsiteDining")]
        public string? OnsiteDining { get; set; }

        [JsonPropertyName("diningcount")]
        public string? DiningCount { get; set; }
    }

    // ============================================================
    // HOTEL ACTIVITIES
    // ============================================================

    public sealed class ResortActivities
    {
        [JsonPropertyName("OnsiteRecreation")]
        public string? OnsiteRecreation { get; set; }

        [JsonPropertyName("OffsiteRecreation")]
        public string? OffsiteRecreation { get; set; }
    }

    // ============================================================
    // HOTEL ROOMS
    // ============================================================

    public sealed class ResortRooms
    {
        [JsonPropertyName("HotelRoomTypes")]
        public string? HotelRoomTypes { get; set; }
    }

    // ============================================================
    // CURRENT PROMOTIONS
    // ============================================================

    public sealed class ResortCurrentPromotions
    {
        [JsonPropertyName("Titles")]
        public string? Titles { get; set; }

        [JsonPropertyName("ShortDescriptions")]
        public string? ShortDescriptions { get; set; }

        [JsonPropertyName("LongDescriptions")]
        public string? LongDescriptions { get; set; }

        [JsonPropertyName("ValidBookingDatesLow")]
        public string? ValidBookingDatesLow { get; set; }

        [JsonPropertyName("ValidBookingDatesHigh")]
        public string? ValidBookingDatesHigh { get; set; }

        [JsonPropertyName("Disclaimers")]
        public string? Disclaimers { get; set; }

        [JsonPropertyName("TravelDatesLow")]
        public string? TravelDatesLow { get; set; }

        [JsonPropertyName("TravelDatesHigh")]
        public string? TravelDatesHigh { get; set; }
    }

    // ============================================================
    // HOTEL REVIEW RESPONSE
    // ============================================================

    public sealed class HotelReviewResponse
    {
        [JsonPropertyName("total average rating")]
        public double TotalAverageRating { get; set; }

        [JsonPropertyName("total review count")]
        public int TotalReviewCount { get; set; }

        [JsonPropertyName("recommended ratio")]
        public double RecommendedRatio { get; set; }

        [JsonPropertyName("rating wise percentage")]
        public string? RatingWisePercentage { get; set; }

        [JsonPropertyName("Guests would recommend this to a friend")]
        public string? GuestsWouldRecommend { get; set; }

        [JsonPropertyName("service properties")]
        public List<ServiceProperty> ServiceProperties { get; set; } = [];

        [JsonPropertyName("Hotel Reviews")]
        public List<HotelReview> HotelReviews { get; set; } = [];
    }

    // ============================================================
    // SERVICE PROPERTY REVIEW
    // ============================================================

    public sealed class ServiceProperty
    {
        [JsonPropertyName("service property name")]
        public string? ServicePropertyName { get; set; }

        [JsonPropertyName("service property rating out of 5")]
        public double ServicePropertyRating { get; set; }
    }

    // ============================================================
    // HOTEL REVIEW
    // ============================================================

    public sealed class HotelReview
    {
        [JsonPropertyName("review comment")]
        public string? ReviewComment { get; set; }

        [JsonPropertyName("review title")]
        public string? ReviewTitle { get; set; }

        [JsonPropertyName("review rating")]
        public double ReviewRating { get; set; }
    }
}

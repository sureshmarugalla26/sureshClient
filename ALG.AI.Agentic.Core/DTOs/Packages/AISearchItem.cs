using System.Text.Json.Serialization;

namespace ALG.AI.Agentic.Core.DTOs.Packages
{
    public class AISearchItem
    {
        [JsonPropertyName("@search.score")]
        public decimal SearchScore { get; set; }
        public string? uid { get; set; }
        public string? HotelName { get; set; }
        public string? HotelAddress { get; set; }
        public string? HotelThemes { get; set; }
        public string? HotelRating { get; set; }
        public string? HotelImage { get; set; }
        public string? HotelCode { get; set; }
        public string? HotelLatitude { get; set; }
        public string? HotelLongitude { get; set; }
        public string? OriginName { get; set; }
        public string? DestinationName { get; set; }
        public string? OriginCode { get; set; }
        public string? DestinationCode { get; set; }
        public string? DepartureDate { get; set; }
        public string? ReturnDate { get; set; }
        public int PackagePrice { get; set; }
        public int Nights { get; set; }
    }

    public class SearchItemArguments
    {
        public string? OriginName { get; set; }
        public string? OriginCode { get; set; }
        public string? DestinationName { get; set; }
        public string? TravelMonth { get; set; }
        public string? Price { get; set; }
        public int? MinPrice { get; set; } = 0;
        public int? MaxPrice { get; set; } = 0;
        public string? HotelThemes { get; set; }
        public string? DepartureDate { get; set; }
        public string? ReturnDate { get; set; }
        public int Nights { get; set; } = 0;
        public double? MinHotelRating { get; set; }
        public double? MaxHotelRating { get; set; }
        public int? Top { get; set; } = 0;
        public string? HotelAmenities { get; set; }
        public string? HotelName { get; set; }
        public string? Excursions { get; set; }
        public string? Restaurants { get; set; }
        public string? Activities { get; set; }
        public string? StartDay { get; set; }
        public string? EndDay { get; set; }
        public string? Enquiry { get; set; }
        public bool HasDestination { get; set; }
        public string? ReputedSite { get; set; }
    }


    public class PackageInputs
    {
        [JsonPropertyName("originName")]
        public string? OriginName { get; set; }

        [JsonPropertyName("OriginCode")]
        public string? OriginCode { get; set; }

        [JsonPropertyName("destinationName")]
        public string? DestinationName { get; set; }

        [JsonPropertyName("month")]
        public string? Month { get; set; }

        [JsonPropertyName("minimumPrice")]
        public string? MinimumPrice { get; set; }

        [JsonPropertyName("maximumPrice")]
        public string? MaximumPrice { get; set; }

        [JsonPropertyName("departureDate")]
        public string? DepartureDate { get; set; }

        [JsonPropertyName("returnDate")]
        public string? ReturnDate { get; set; }

        [JsonPropertyName("minimumRating")]
        public string? MinimumRating { get; set; }

        [JsonPropertyName("maximumRating")]
        public string? MaximumRating { get; set; }

        [JsonPropertyName("hotelThemes")]
        public string? HotelThemes { get; set; }

        [JsonPropertyName("hotelAmenities")]
        public string? HotelAmenities { get; set; }

        [JsonPropertyName("restaurantsName")]
        public string? RestaurantsName { get; set; }

        [JsonPropertyName("hotelActivities")]
        public string? HotelActivities { get; set; }

        [JsonPropertyName("nights")]
        public string? Nights { get; set; }

        [JsonPropertyName("hotelName")]
        public string? HotelName { get; set; }

        [JsonPropertyName("tripStartDay")]
        public string? TripStartDay { get; set; }

        [JsonPropertyName("tripEndDay")]
        public string? TripEndDay { get; set; }

        [JsonPropertyName("enquiry")]
        public string? Enquiry { get; set; }

        [JsonPropertyName("reputedSite")]
        public string? ReputedSite { get; set; }

        [JsonPropertyName("order")]
        public string? Order { get; set; }

        [JsonPropertyName("excludedDestinations")]
        public string? ExcludedDestinations { get; set; }

        [JsonPropertyName("excludedThemes")]
        public string? ExcludedThemes { get; set; }

        [JsonPropertyName("excludedAmenities")]
        public string? ExcludedAmenities { get; set; }

        [JsonPropertyName("excludedActivities")]
        public string? ExcludedActivities { get; set; }

        [JsonPropertyName("excludedHotelNames")]
        public string? ExcludedHotelNames { get; set; }

        [JsonPropertyName("excludedNights")]
        public string? ExcludedNights { get; set; }

        [JsonPropertyName("excludedOrigins")]
        public string? ExcludedOrigins { get; set; }

        [JsonPropertyName("ListType")]
        public string? ListType { get; set; }

        [JsonPropertyName("destinationCode")]
        public string? DestinationCode { get; set; }

    }

    public class ChatPromptInputs
    {
        public PackageInputs? PackageInputs { get; set; }
    }
    public class ServiceRequestPrompt
    {
        public bool isServiceRequest { get; set; }
    }
    public class IsImageViewRequestPrompt
    {
        public bool isImageRelated { get; set; }
    }
    public class BlackFridayDealRequestPrompt
    {
        public bool isBlackFridayDeal { get; set; }
    }
}

using OpenAI.Chat;
using MCPClient.API.StateManagement.Chat;
namespace MCPClient.API.StateManagement.Models
{
    public class PackageExtractionResult
    {
        public string? OriginCode { get; set; }
        public string? OriginName { get; set; }

        public string? DestinationCode { get; set; }
        public string? DestinationName { get; set; }

        public string? Month { get; set; }

        public string? DepartureDate { get; set; }

        public string? ReturnDate { get; set; }

        public string? Nights { get; set; }

        public string? MinPrice { get; set; }

        public string? MaximumPrice { get; set; }

        public string? MinHotelRating { get; set; }

        public string? MaxHotelRating { get; set; }

        public string? HotelName { get; set; }

        public string? HotelThemes { get; set; } 

        public string? Amenities { get; set; } 

        public string? Activities { get; set; }

        public TokenUsage? Usage { get; set; }

        public string? Assistant { get; set; }


        public string? FollowUpQuestion { get; set; }


        public List<string> FollowupOptions { get; set; } = [];

    }

    
}

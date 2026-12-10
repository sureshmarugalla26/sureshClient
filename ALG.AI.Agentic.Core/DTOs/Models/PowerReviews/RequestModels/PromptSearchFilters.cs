using System.Text.Json.Serialization;

namespace ALG.AI.Agentic.Core.DTOs.Models.PowerReviews.RequestModels
{
    public class PromptSearchFilters
    {

        [JsonPropertyName("city")]
        public string? City { get; set; }

        [JsonPropertyName("HotelName")]
        public string? HotelName { get; set; }

        [JsonPropertyName("MinRating")]
        public double? MinRating { get; set; }

        [JsonPropertyName("MaxRating")]
        public double? MaxRating { get; set; }

        [JsonPropertyName("Aspect")]
        public string? Aspect { get; set; }

        [JsonPropertyName("Keywords")]
        public List<string> Keywords { get; set; } = new();

        // NEW: categories user cares about
        //[JsonPropertyName("categories")]
        //public List<string>? Categories { get; set; }
    }
}

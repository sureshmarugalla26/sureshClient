namespace ModelDataService.ModelEntities.PowerReview
{
    public class PowerReviewResponse
    {
        // Added properties that repository expects to set
        public Guid ReviewId { get; set; }
        public string? CityName { get; set; }
        public string? HotelName { get; set; }
        public string? HotelCode { get; set; }

        public string? ReviewTitle { get; set; }
        public string? ReviewerName { get; set; }

        // Keep both ReviewText and ReviewComment if other code uses them.
        public string? ReviewText { get; set; }
        public string? ReviewComment { get; set; }

        public string AssistanceReply { get; set; } = string.Empty;

        // Rating moved to nullable double to reflect possible NULLs in DB
        public double? Rating { get; set; }

        public double? MinRating { get; set; }
        public double? MaxRating { get; set; }
        public double Distance { get; set; }
        public double AvgRating { get; set; }
        public int ReviewCount { get; set; }
        public string? Sentiment { get; set; }
        public DateTime? CreatedDate { get; set; }

        public double HotelAvgRating { get; set; }
        public double BarRating { get; set; }
        public double BeachRating { get; set; }
        public double CleanlinessRating { get; set; }
        public double FoodRating { get; set; }
        public double DrinksRating { get; set; }
        public double LocationRating { get; set; }
        public double PoolRating { get; set; }
        public double RoomRating { get; set; }
        public double ServiceRating { get; set; }
        public double RecommendPercent { get; set; }
    }
}

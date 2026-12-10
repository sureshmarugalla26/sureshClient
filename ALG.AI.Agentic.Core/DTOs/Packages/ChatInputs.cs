namespace ALG.AI.Agentic.Core
{
    public sealed class ChatInputs
    {
        public int Id { get; set; }
        public string? SessionId { get; set; }
        public string? Origin { get; set; }
        public string? Destination { get; set; }
        public string? Month { get; set; }
        public string? MinPrice { get; set; }
        public string? MaxPrice { get; set; }
        public string? DepartureDate { get; set; }
        public string? ReturnDate { get; set; }
        public string? SuggestionCode { get; set; }
        public string? MinHotelRating { get; set; }
        public string? MaxHotelRating { get; set; }
        public string? HotelThemes { get; set; }
        public string? Amenities { get; set; }
        public string? Excursions { get; set; }
        public string? Restaurants { get; set; }
        public string? Activities { get; set; }
        public string? Nights { get; set; }
        public string? HotelName { get; set; }
        public string? StartDay { get; set; }
        public string? EndDay { get; set; }
        public string? CalStartDate { get; set; }
        public string? CalEndDate { get; set; }
        public bool HasDestination { get; set; }
        public bool IsLowest { get; set; }
        public bool IsHighest { get; set; }
        public string? Enquiry { get; set; }
        public string? NotExistOrigin { get; set; }
        public string? ExcludedDestinations { get; set; }
        public string? ExcludedThemes { get; set; }
        public string? ExcludedAmenities { get; set; }
        public string? ExcludedActivities { get; set; }
        public string? ExcludedHotelNames { get; set; }
        public string? ExcludedNights { get; set; }
        public string? ExcludedOrigins { get; set; }
        public string? ListType { get; set; }
        public string? DestinationCode { get; set; }

        /// <summary>
        /// When true, these inputs replace the session's saved search inputs instead of merging into
        /// them ([ai].[sp_Chat_ManageChatInputs] @RevertBack = 1). The merge keeps an old value
        /// wherever a new one is empty, so a cleared or changed filter came back on every search.
        /// MCPClient sets it on the searches it builds from its full trip state; calls the model
        /// makes itself leave it false and keep the merge.
        /// </summary>
        public bool ReplaceSavedInputs { get; set; }

        /// <summary>
        /// Model tokens this chat turn used up to the package search, summed over every model call
        /// in the turn. MCPServer saves them with the response (InsertResponse); 0 when not counted.
        /// </summary>
        public int OutputTokenCount { get; set; }

        /// <inheritdoc cref="OutputTokenCount"/>
        public int InputTokenCount { get; set; }

    }
}

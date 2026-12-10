
using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Models.Resort.HotelImages;
using MCPClient.API.StateManagement.Chat;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MCPClient.API.Models.Chat
{
    public sealed class ChatResponse
    {
        public int Status { get; set; }

        public string? ErrorMessage { get; set; }

        public ChatResponseData Data { get; set; } = new();
    }

    public sealed class ChatResponseData
    {
        public string? IsResortFlag { get; set; }

        public string? IsMenuFlag { get; set; }

        public string? IsPowerReviewFlag { get; set; }

        public string? PackagesFlag { get; set; }

        public string? IsImageFlag { get; set; }

        public string? ResortImagesFlag { get; set; }
        public string? User { get; set; }

        public string? Assistant { get; set; }

        public string FollowUpQuestion { get; set; } = string.Empty;

        public List<FollowupOptions> FollowupOptions { get; set; } = new();

        // Spec 0005: omitted when null. Non-null only with a follow-up question or option.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public FollowUpComponent? FollowUpComponent { get; set; }

        // Spec 0014: the session's one departure origin ("MLI"), on every orchestrator reply; AI-UI syncs
        // its "Flying from" pill to it. Omitted on replies that never reach the orchestrator (blocked, errors).
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? SelectedOrg { get; set; }

        // ============================================================
        // Greeting
        // ============================================================


        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public GreetingResponse? GreetingResponse { get; set; }

        // ============================================================
        // Packages
        // ============================================================

        public List<Package> Packages { get; set; } = new();

        // ============================================================
        // PowerReview
        // ============================================================

        public List<PowerReviewPackage> PowerPackages { get; set; } = new();

        /// <summary>
        /// Set when the packages are alternatives, not matches for the search (the closest found
        /// nearby): "Closest matches · without your filters: kids clubs". Absent otherwise.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? PackagesNote { get; set; }

        // ============================================================
        // Capability Flags
        // ============================================================

       

        // ============================================================
        // Hotel Images
        // ============================================================

        public List<HotelImage> HotelImages { get; set; } = new();

        // ============================================================
        // Restaurant Menu
        // ============================================================

        public List<RestaurantMenu> RestaurantMenu { get; set; } = new();
        public string? Disclaimer { get; set; } = "*Package prices shown are the lowest found within the past 24 hours. Prices and availability subject to change. Additional terms may apply <a href='https://www.cheapcaribbean.com/legal/privacy-policy' aria-label='More information about your privacy, opens in a new tab' rel='noopener' target='_blank'>Privacy Policy</a>";

        // ============================================================
        // Unified Resort Content
        // ============================================================

        public Dictionary<string, JsonElement>? ResortContent { get; set; }


    }

    // ================================================================
    // PowerReview
    // ================================================================

    public sealed class PowerReviewPackage
    {
        public string? HotelName { get; set; }
    }

    // ================================================================
    // Routing Response
    // ================================================================

    public sealed class RoutingResponse
    {
        public bool McpRequired { get; init; }

        public string? Reason { get; init; }
    }

    public sealed class ProcessedToolResponse
    {
        public string Server { get; init; } = string.Empty;

        public string Tool { get; init; } = string.Empty;
    }

    // ================================================================
    // Restaurant Menu Models
    // ================================================================

    public class RestaurantMenu
    {
        public string? RestaurantName { get; set; }

        public string? RestaurantType { get; set; }

        public string? Description { get; set; }

        public string? CuisineType { get; set; }

        public string? Attire { get; set; }

        public string? MenuDisclaimer { get; set; }

        public List<string> DietaryOptions { get; set; } = new();

        public List<string> Tags { get; set; } = new();

        public string? Hours { get; set; }

        public List<RestaurantMenuCategory> Categories { get; set; } = new();
    }

    public sealed class RestaurantMenuCategory
    {
        public string? CategoryName { get; set; }

        public string? CategoryDescription { get; set; }

        public List<RestaurantMenuItem> Items { get; set; } = new();
    }

    public sealed class RestaurantMenuItem
    {
        public string? ItemName { get; set; }

        public string? ItemDescription { get; set; }

        public List<string> DietaryTags { get; set; } = new();
    }

    // ================================================================
    // Package Model
    // ================================================================

    public class Package
    {
        public string? uid { get; set; }

        /// <summary>
        /// On an alternative package only: how it differs from the search - its own dates and
        /// length ("Alternative · Dec 7 to Dec 11 · 4 nights"). Absent on a matching package.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? MatchNote { get; set; }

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

        public string? PackagePrice { get; set; }

        public string? Nights { get; set; }

        public decimal TemperatureMinimumValue { get; set; }

        public decimal TemperatureMaximumValue { get; set; }

        public decimal PrecipitationValue { get; set; }

        // Beyond the reference client, which dropped them. Omitted when null; left out of saved chat history.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ICollection<ALG.AI.Agentic.Core.DTOs.Packages.Excursion>? Excursions { get; set; }

        public string? HotelAmenities { get; set; }

        public string? ReadOut { get; set; }

        public string? DestinationShortName { get; set; }

        public string? OnlyHotelName { get; set; }

        public string? ActivitiesName { get; set; }

        public string? ProductID { get; set; }
    }

}
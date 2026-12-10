namespace ALG.AI.Agentic.Core.DTOs.Models.RestaurantMenu
{
    public class HotelMenuData
    {
        public string HotelCode { get; set; } = "";
        public string HotelName { get; set; } = "";

        public string HotelDescription { get; set; } = "";

        public string Destination { get; set; } = "";

        public string DestCode { get; set; } = ""; // ← ADD
        public string Pid { get; set; } = ""; // ← ADD

        public string LastUpdated { get; set; } = "";
        public List<string> SourceURLs { get; set; } = new();
        public List<Restaurant> Restaurants { get; set; } = new();
    }

    public class Restaurant
    {
        public string RestaurantName { get; set; } = "";
        public string RestaurantType { get; set; } = "";
        public string Description { get; set; } = "";
        public string CuisineType { get; set; } = "";
        public string Attire { get; set; } = "";
        public string Location { get; set; } = "";
        public string PhoneNumber { get; set; } = "";
        public bool IsGenerated { get; set; }
        public string MenuDisclaimer { get; set; } = "";
        public List<string> MealType { get; set; } = new();
        public List<string> DietaryOptions { get; set; } = new();
        public List<string> Tags { get; set; } = new();
        public List<string> SourceURLs { get; set; } = new();
        public OperatingHours OperatingHours { get; set; } = new();
        public List<MenuCategory> MenuCategories { get; set; } = new();
    }

    public class OperatingHours
    {
        public string Breakfast { get; set; } = "";
        public string Lunch { get; set; } = "";
        public string Dinner { get; set; } = "";
        public string AllDay { get; set; } = "";
        public string Bar { get; set; } = "";
    }

    public class MenuCategory
    {
        public string CategoryName { get; set; } = "";
        public string CategoryDescription { get; set; } = "";
        public List<MenuItem> Items { get; set; } = new();
    }

    public class MenuItem
    {
        public string ItemName { get; set; } = "";
        public string ItemDescription { get; set; } = "";
        public double? Price { get; set; }
        public string Currency { get; set; } = "USD";
        public bool IsVegetarian { get; set; }
        public bool IsSignatureDish { get; set; }
        public bool Available { get; set; } = true;
        public List<string> DietaryTags { get; set; } = new();
        public List<string> Allergens { get; set; } = new();
    }


    // ── API response models — structured to match the Figma UI exactly ─────────────

    /// <summary>
    /// A single menu item within a category.
    /// Renders as: teal item name + description below it.
    /// </summary>
    public class ResponseMenuItem
    {
        public string ItemName { get; set; } = "";
        public string ItemDescription { get; set; } = "";
        public List<string> DietaryTags { get; set; } = new();
    }

    /// <summary>
    /// A menu category with its matched items.
    /// Renders as: bold category header + list of teal item names with descriptions.
    /// </summary>
    public class ResponseCategory
    {
        public string CategoryName { get; set; } = "";
        public string CategoryDescription { get; set; } = "";
        public List<ResponseMenuItem> Items { get; set; } = new();
    }

    /// <summary>
    /// One restaurant card — matches the white card in the Figma design.
    ///
    /// Layout:
    ///   RestaurantName  (bold, large)
    ///   Subtitle        ("Restaurant Menu")
    ///   ─────────────────────────────────
    ///   CategoryName    (bold)
    ///     ItemName      (teal)
    ///     ItemDescription (grey, optional)
    ///
    ///     ItemName      (teal)
    ///     ...
    /// </summary>
    public class ResponseRestaurantCard
    {
        public string RestaurantName { get; set; } = "";
        public string RestaurantType { get; set; } = "";
        public string Description { get; set; } = "";
        public string CuisineType { get; set; } = "";
        public string Attire { get; set; } = "";
        public string MenuDisclaimer { get; set; } = "";
        public List<string> DietaryOptions { get; set; } = new();
        public List<string> Tags { get; set; } = new();
        public string? Hours { get; set; }
        public List<ResponseCategory> Categories { get; set; } = new();
    }


    public class ChatResponse
    {
        public string Message { get; set; } = "";
        public int MatchCount { get; set; }
        public List<ResponseRestaurantCard> Restaurants { get; set; } = new();
    }

    // ── Hotel level response ──────────────────────────────────────────────────────

    public class HotelMenuChatResponse
    {
        public string AssistantReply { get; set; } = string.Empty;
        public bool IsMenuView { get; set; } = true;
        public bool IsImageView { get; set; } = false;
        public List<ResponseRestaurantCard> Restaurants { get; set; } = new();
    }

    // ── System responses ──────────────────────────────────────────────────────────

    public class HotelInfoResponse
    {
        public string HotelCode { get; set; } = string.Empty;
        public string HotelName { get; set; } = string.Empty;
        public string Destination { get; set; } = string.Empty;
        public List<string> Restaurants { get; set; } = new();
        public int TotalItems { get; set; }
        public string Source { get; set; } = string.Empty;
    }

    public class HealthResponse
    {
        public string Status { get; set; } = "ok";
        public string Source { get; set; } = "";
        public string Deployment { get; set; } = "";
        public List<string> Cached { get; set; } = new();
    }

    // ── Internal: shape returned by Azure OpenAI ──────────────────────────────────

    public class AISearchResponse
    {
        public string Message { get; set; } = "";
        public int MatchCount { get; set; }
        public List<AIRestaurant> Restaurants { get; set; } = new();
    }

    public class AIRestaurant
    {
        public string RestaurantName { get; set; } = "";
        public List<AICategory> Categories { get; set; } = new();
    }

    public class AICategory
    {
        public string CategoryName { get; set; } = "";
        public List<AIItem> Items { get; set; } = new();
    }

    public class AIItem
    {
        public string ItemName { get; set; } = "";
        public string ItemDescription { get; set; } = "";
    }

    public class AIMenuResponse
    {
        public string? AssistantReply { get; set; } = string.Empty;
        public bool IsMenuView { get; set; } = false;
        public List<ResponseRestaurantCard> restaurants = new();
    }
    public class IsMenuiewRequestPrompt
    {
        public bool isMenuRelated { get; set; }
    }
}

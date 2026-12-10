using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ModelDataService.ModelEntities.RestaurantMenu
{
    public class HotelMenuData
    {
        public string HotelCode { get; set; } = "";
        public string HotelName { get; set; } = "";
        public string HotelDescription { get; set; } = "";
        public string Destination { get; set; } = "";
        public string DestCode { get; set; } = "";
        public string Pid { get; set; } = "";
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
}

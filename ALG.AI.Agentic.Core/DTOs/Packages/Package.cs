using System.Text.Json.Serialization;

namespace ALG.AI.Agentic.Core.DTOs.Packages
{
    public sealed class Package

    {

        [JsonPropertyName("uid")]

        public string? Uid { get; set; }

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

        public ICollection<Excursion>? Excursions { get; set; }

        public string? HotelAmenities { get; set; }

        public string? ReadOut { get; set; }

        public string? DestinationShortName { get; set; }

        public string? OnlyHotelName { get; set; }

        public string? ActivitiesName { get; set; }

        public string? ProductID { get; set; }

    }

}

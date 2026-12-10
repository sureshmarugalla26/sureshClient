using ALG.AI.Agentic.Core.DTOs.Packages;
using System.Data;
using Microsoft.Data.SqlClient; 

namespace ModelDataService.Utilities
{
    public static class PackageUtility
    {
        public static Package GetPackage(
            DataRow reader)
        {
            var package = new Package
            {
                Uid =
                    reader["uid"].ToString(),

                OriginCode =
                    reader["OriginCode"].ToString(),

                DestinationCode =
                    reader["DestinationCode"].ToString(),

                OriginName =
                    reader["OriginName"].ToString(),

                DestinationName =
                    reader["DestinationName"].ToString(),

                DepartureDate =
                    GetDateOrNull(
                        reader,
                        "DepartureDate"),

                ReturnDate =
                    GetDateOrNull(
                        reader,
                        "ReturnDate"),

                HotelCode =
                    reader["HotelCode"].ToString(),

                HotelName =
                    reader["HotelName"].ToString(),

                HotelImage =
                    reader["HotelImage"].ToString(),

                HotelAddress =
                    reader["HotelAddress"].ToString(),

                HotelLatitude =
                    reader["HotelLatitude"].ToString(),

                HotelLongitude =
                    reader["HotelLongitude"].ToString(),

                HotelRating =
                    reader["HotelRating"].ToString(),

                HotelThemes =
                    reader["HotelThemes"].ToString(),

                PackagePrice =
                    reader["PackagePrice"].ToString(),

                Nights =
                    reader["Nights"].ToString(),

                TemperatureMinimumValue =
                    reader["TemperatureMinimumValue"] != DBNull.Value
                        ? Convert.ToDecimal(
                            reader["TemperatureMinimumValue"])
                        : 0,

                TemperatureMaximumValue =
                    reader["TemperatureMaximumValue"] != DBNull.Value
                        ? Convert.ToDecimal(
                            reader["TemperatureMaximumValue"])
                        : 0,

                PrecipitationValue =
                    reader["PrecipitationValue"] != DBNull.Value
                        ? Convert.ToDecimal(
                            reader["PrecipitationValue"])
                        : 0,

                HotelAmenities =
                    reader["HotelAmenities"] != DBNull.Value
                        ? reader["HotelAmenities"].ToString()
                        : string.Empty,

                ActivitiesName =
                    reader["ActivitiesName"] != DBNull.Value
                        ? reader["ActivitiesName"].ToString()
                        : string.Empty,

                ProductID =
                    reader["ProductID"] != DBNull.Value
                        ? reader["ProductID"].ToString()
                        : string.Empty
            };

            return package;
        }

        public static Excursion GetExcursion(
            SqlDataReader reader)
        {
            var excursion = new Excursion
            {
                Dest_Code =
                    reader["Dest_Code"].ToString(),

                Week_Day =
                    reader["Week_Day"].ToString(),

                ProductName =
                    reader["ProductName"].ToString(),

                BookLink =
                    reader["BookLink"].ToString()
            };

            return excursion;
        }

        public static string? GetDateOrNull(
            DataRow reader,
            string columnName)
        {
            object value =
                reader[columnName];

            if (value != DBNull.Value &&
                DateTime.TryParse(
                    value.ToString(),
                    null,
                    System.Globalization.DateTimeStyles.None,
                    out DateTime date))
            {
                return date.ToString("yyyy-MM-dd");
            }

            return null;
        }

        public static string GetDayName(
            string departureDate)
        {
            if (!string.IsNullOrEmpty(
                    departureDate))
            {
                return Convert
                    .ToDateTime(departureDate)
                    .ToString("dddd");
            }

            return string.Empty;
        }

        public static string GetDestinationShortName(
            string destinationName)
        {
            var destinations =
                new Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["Antigua"] = "Antigua",
                    ["Aruba"] = "Aruba",
                    ["Cancun - Cancun AND Riviera Maya"] = "Cancun",
                    ["Cozumel"] = "Cozumel",
                    ["Curacao"] = "Curacao",
                    ["Dominican Republic - Puerto Plata"] = "Puerto Plata",
                    ["Dominican Republic - Punta Cana"] = "Punta Cana, DR",
                    ["Jamaica - Montego Bay"] = "Jamaica",
                    ["Los Cabos"] = "Los Cabos",
                    ["Nassau/Paradise Island - Nassau - Bahamas"] = "Nassau",
                    ["Puerto Rico - San Juan"] = "San Juan",
                    ["Puerto Vallarta - Riviera Nayarit"] = "Puerto Vallarta",
                    ["St. Martin/St. Maarten"] = "St. Martin",
                    ["Turks and Caicos"] = "Turks & Caicos",
                    ["Cartagena"] = "Cartagena",
                    ["Costa Rica-Liberia"] = "Costa Rica",
                    ["Costa Rica-San Jose"] = "San Jose",
                    ["Panama City-Panama"] = "Panama City, Panama",
                    ["St.Lucia"] = "St.Lucia",
                    ["Hawaii-Honolulu-Oahu"] = "Honolulu",
                    ["Fort Lauderdale"] = "Fort Lauderdale",
                    ["Miami"] = "Miami",
                    ["St. Lucia"] = "St. Lucia",
                    ["Hawaii-Maui"] = "Maui",
                    ["Dominican Republic-La Romana"] = "La Romana",
                    ["Dominican Republic-Santo Domingo"] = "Santo Domingo",
                    ["Mazatlan"] = "Mazatlan",
                    ["Dominican Republic-Santiago"] = "Santiago",
                    ["Grand Cayman"] = "Cayman"
                };

            return destinations.TryGetValue(
                destinationName,
                out var shortName)
                ? shortName
                : destinationName;
        }
    }
}

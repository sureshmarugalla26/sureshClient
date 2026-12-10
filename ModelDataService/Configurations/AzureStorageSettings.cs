using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ModelDataService.Configurations
{
    public sealed class AzureStorageSettings
    {
        public const string SectionName = "AzureStorage";

        public string ContainerName { get; init; } = string.Empty;
        public string HotelChatData { get; init; } = string.Empty;
        public string HotelImageSchema { get; init; } = string.Empty;
        public string RestaurantMenu { get; init; } = string.Empty;
        //public string ImageApiBaseUrl { get; init; } = string.Empty;
        public string ImageAPIBaseURL { get; init; } = string.Empty;
    }
}

namespace ModelDataService
{
    public class ArizeSettings
    {
        public const string SectionName = "ArizeSettings";

        public string Endpoint { get; set; } = string.Empty;
        public string SpaceId { get; set; } = string.Empty;
        public string ApiKey { get; set; } = string.Empty;
        public string ServiceName { get; set; } = string.Empty;
        public string Environment { get; set; } = string.Empty;
        public string MainShellyModelId { get; set; } = string.Empty;
        public string ResortShellyModelId { get; set; } = string.Empty;
    }
}

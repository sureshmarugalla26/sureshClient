namespace ModelDataService.Configurations
{
    public sealed class ConnectionStringSettings
    {
        public const string SectionName = "ConnectionString";

        public string AzureBlobStorage { get; init; } = string.Empty;
        public string Redis { get; init; } = string.Empty;
        public string PostgreSql { get; init; } = string.Empty;
        public string SqlConnection { get; init; } = string.Empty;

        
    }
}

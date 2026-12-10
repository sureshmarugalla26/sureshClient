namespace MCPClient
{
    public class ToxicityAnalysisSettings
    {
        public const string ConfigName = "ToxicityAnalysisSettings";
        public string Endpoint { get; set; } = string.Empty;
        public string ApiKey { get; set; } = string.Empty;

    }
}

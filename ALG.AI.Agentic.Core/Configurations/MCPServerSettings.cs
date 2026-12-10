namespace ALG.AI.Agentic.Core
{
    public class MCPServerSettings
    {
        public const string SectionName = "MCPServerSettings";

        public string BaseUrl { get; init; } = string.Empty;
        public string ToolURL { get; init; } = string.Empty;
        public string SessionAPiEndpoint { get; init; } = string.Empty;
        public string DataApiEndpoint { get; init; } = string.Empty;
    }
}

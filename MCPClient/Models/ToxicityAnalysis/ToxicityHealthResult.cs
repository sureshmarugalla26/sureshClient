namespace MCPClient
{
    public class ToxicityHealthResult
    {
        public bool IsHealthy { get; set; }
        public string Check { get; set; } = "";
        public string Message { get; set; } = "";
        public int? StatusCode { get; set; }
    }
}

namespace MCPClient
{
    public class ContentSafetyResult
    {
        public int ViolenceSeverity { get; set; } = 0;
        public int SelfHarmSeverity { get; set; } = 0;
        public int HateSeverity { get; set; } = 0;
        public int SexualSeverity { get; set; } = 0;
    }
}

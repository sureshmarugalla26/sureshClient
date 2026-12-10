public class GreetingResponse
{
    public string SummaryMessage { get; set; } = string.Empty;

    public string FollowUpQuestion { get; set; } = string.Empty;

    public List<string> FollowUpOptions { get; set; } = [];
}
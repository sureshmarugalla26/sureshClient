namespace MCPClient
{
    public interface IToxicityAnalysisService
    {
        Task<ToxicityHealthResult> APIConfigHealth(string? prompt = null);
        Task<ToxicityScores> GetToxicityScoresAsync(string text);

    }
}

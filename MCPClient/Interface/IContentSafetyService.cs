namespace MCPClient
{
    public interface IContentSafetyService
    {
        Task<ContentSafetyResult> AnalyzeTextAsync(string text);
    }
}

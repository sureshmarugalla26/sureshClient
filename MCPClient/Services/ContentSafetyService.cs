using Azure;
using Azure.AI.ContentSafety;
using Microsoft.Extensions.Options;

namespace MCPClient.Services
{
    public class ContentSafetyService : IContentSafetyService
    {
        private readonly ContentSafetyClient _contentSafetyClient;
        private readonly ContentSafetySettings _contentSafetySettings;

        public ContentSafetyService(IOptions<ContentSafetySettings> contentSafetySettings)
        {
            ArgumentNullException.ThrowIfNull(contentSafetySettings);
            _contentSafetySettings = contentSafetySettings.Value;
            _contentSafetyClient = new ContentSafetyClient(
                new Uri(_contentSafetySettings.Endpoint),
                new AzureKeyCredential(_contentSafetySettings.ApiKey)
                );
        }

        public async Task<ContentSafetyResult> AnalyzeTextAsync(string text)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(text);

            var response = await _contentSafetyClient.AnalyzeTextAsync(new AnalyzeTextOptions(text));
            var result = new ContentSafetyResult();
            foreach (var analysis in response.Value.CategoriesAnalysis)
            {
                SetSeverity(result, analysis);
            }
            return result;
        }

        private static void SetSeverity(ContentSafetyResult result, TextCategoriesAnalysis analysis)
        {
            var severity = analysis.Severity.GetValueOrDefault();
            if (analysis.Category == TextCategory.Violence)
            {
                result.ViolenceSeverity = severity;
            }
            else if (analysis.Category == TextCategory.SelfHarm)
            {
                result.SelfHarmSeverity = severity;
            }
            else if (analysis.Category == TextCategory.Hate)
            {
                result.HateSeverity = severity;
            }
            else if (analysis.Category == TextCategory.Sexual)
            {
                result.SexualSeverity = severity;
            }
        }
    }
}

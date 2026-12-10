using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ModelDataService.Configurations
{
    public sealed class OpenAISettings
    {
        public const string SectionName = "OpenAISettings";

        public string Endpoint { get; init; } = string.Empty;
        public string ApiKey { get; init; } = string.Empty;
        public string DeploymentName { get; init; } = string.Empty;
        public string EmbeddingDeploymentName { get; init; } = string.Empty;
        public int MaxConversationTokens { get; init; }
        public int ChoiceCount { get; init; }
        public int MaxTokens { get; init; }
        public double Temperature { get; init; }
    }
}

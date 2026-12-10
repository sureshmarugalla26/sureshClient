namespace ALG.AI.Agentic.Core
{
    public class OpenAISettings
    {
        public const string ConfigName = "OpenAISettings";

        public string? OpenAIEndpoint { get; set; }
        public string? OpenAIKey { set; get; }
        public string? CompletionsModelOrDeployment { set; get; }
        public string? EmbeddingsModelOrDeployment { get; set; }
        public int MaxConversationTokens { get; set; }
        public int ChoiceCount { get; set; }
        public int MaxTokensCount { get; set; }
        public float Temperature { get; set; }
        public int IGMaxTokensCount { get; set; }
        public string? IGCompletionsModelOrDeployment { set; get; }

        public string? CompletionsModelOrDeployment4omini { set; get; }
        public string? ResortShellyOpenAIEndpoint { get; set; }
        public string? ResortShellyCompletionsModelOrDeployment { get; set; }
        public string? ResortShellyOpenAIKey { get; set; }
        public string? DeploymentModelName { get; set; }


        public string? OpenAIKey5mini { get; set; }
        public string? OpenAIEndpoint5mini { get; set; }
        public string? CompletionsModelOrDeployment5mini { get; set; }

    }
}

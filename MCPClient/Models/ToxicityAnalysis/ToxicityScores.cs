using System.Text.Json.Serialization;

namespace MCPClient
{
    public class ToxicityResponse
    {
        [JsonPropertyName("toxicity")]
        public ToxicityScores Toxicity { get; set; } = new();
    }

    public class ToxicityScores
    {
        [JsonPropertyName("toxic")]
        public double Toxic { get; set; }

        [JsonPropertyName("severe_toxic")]
        public double SevereToxic { get; set; }

        [JsonPropertyName("obscene")]
        public double Obscene { get; set; }

        [JsonPropertyName("threat")]
        public double Threat { get; set; }

        [JsonPropertyName("insult")]
        public double Insult { get; set; }

        [JsonPropertyName("identity_hate")]
        public double IdentityHate { get; set; }
    }
}

using System.Text.Json;

namespace ALG.AI.Agentic.Core
{
    public sealed class ResortContentResponse
    {
        public string? Response { get; set; }
        public JsonElement? Content { get; set; }
    }
}

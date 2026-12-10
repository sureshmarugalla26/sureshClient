using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ALG.AI.Agentic.Core.Configurations
{
    public class ArizeSettings
    {
        public const string SectionName = "ArizeSettings";

        public string Endpoint { get; set; } = string.Empty;
        public string SpaceId { get; set; } = string.Empty;
        public string ApiKey { get; set; } = string.Empty;
        public string ServiceName { get; set; } = string.Empty;
        public string Environment { get; set; } = string.Empty;
        public string MainShellyModelId { get; set; } = string.Empty;
        public string ResortShellyModelId { get; set; } = string.Empty;

		/// <summary>Prices keyed by model-name prefix ("gpt-5-mini" matches "gpt-5-mini-2025-08-07").</summary>
		public Dictionary<string, LlmModelPrice> ModelPricing { get; set; } = new(StringComparer.OrdinalIgnoreCase);

		/// <summary>Send prompt and reply text on every LLM span.</summary>
		public bool CaptureLlmMessages { get; set; } = true;
	}
}

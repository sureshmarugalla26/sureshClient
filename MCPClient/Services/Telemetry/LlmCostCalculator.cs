using ALG.AI.Agentic.Core.Configurations;
using Microsoft.Extensions.AI;

namespace MCPClient.Services.Telemetry
{
	/// <summary>Cost of one LLM call in USD.</summary>
	public sealed record LlmCost(decimal Prompt, decimal Completion)
	{
		public decimal Total => Prompt + Completion;
	}

	/// <summary>
	/// Turns token usage into USD using ArizeSettings.ModelPricing.
	/// Cached prompt tokens use the cached rate; reasoning tokens are already in the output count.
	/// </summary>
	public sealed class LlmCostCalculator
	{
		private const decimal OneMillion = 1_000_000m;
		private readonly IReadOnlyDictionary<string, LlmModelPrice> _pricing;

		public LlmCostCalculator(IReadOnlyDictionary<string, LlmModelPrice>? pricing)
		{
			_pricing = pricing ?? new Dictionary<string, LlmModelPrice>();
		}

		/// <summary>The price whose key is the longest case-insensitive prefix of the model name.</summary>
		public LlmModelPrice? FindPrice(string? modelName)
		{
			if (string.IsNullOrWhiteSpace(modelName))
				return null;

			LlmModelPrice? best = null;
			var bestLength = -1;
			foreach (var (key, price) in _pricing)
			{
				if (key.Length > bestLength && modelName.StartsWith(key, StringComparison.OrdinalIgnoreCase))
				{
					best = price;
					bestLength = key.Length;
				}
			}
			return best;
		}

		/// <summary>Null when the model has no configured price or there is no usage.</summary>
		public LlmCost? Calculate(string? modelName, UsageDetails? usage)
		{
			if (usage is null)
				return null;
			var price = FindPrice(modelName);
			if (price is null)
				return null;
			var input = usage.InputTokenCount ?? 0;
			var cached = Math.Clamp(usage.CachedInputTokenCount ?? 0, 0, input);
			var uncached = input - cached;
			var output = usage.OutputTokenCount ?? 0;
			var cachedRate = price.CachedInputPerMillion ?? price.InputPerMillion;
			var prompt = (uncached * price.InputPerMillion + cached * cachedRate) / OneMillion;
			var completion = output * price.OutputPerMillion / OneMillion;
			return new LlmCost(prompt, completion);
		}
	}
}

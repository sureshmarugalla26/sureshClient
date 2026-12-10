namespace ALG.AI.Agentic.Core.Configurations
{
	/// <summary>Price of one model in USD per 1 million tokens.</summary>
	public class LlmModelPrice
	{
		public decimal InputPerMillion { get; set; }

		/// <summary>Rate for cached prompt tokens. When null, cached tokens use InputPerMillion.</summary>
		public decimal? CachedInputPerMillion { get; set; }

		public decimal OutputPerMillion { get; set; }
	}
}

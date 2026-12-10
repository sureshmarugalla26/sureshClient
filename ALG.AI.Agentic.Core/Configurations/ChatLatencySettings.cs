namespace ALG.AI.Agentic.Core;

/// <summary>
/// Switches and the tool-catalog refresh interval for the chat latency work (spec 0003). Every key
/// is optional; the defaults below apply when the "ChatLatency" section is absent.
/// </summary>
public sealed class ChatLatencySettings
{
    public const string SectionName = "ChatLatency";

    /// <summary>How long a loaded MCP tool catalog is reused. <see cref="TimeSpan.Zero"/> turns caching off.</summary>
    public TimeSpan ToolCatalogRefreshInterval { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Start package extraction (call B) in parallel with intent detection (call A).</summary>
    public bool SpeculativePackageExtraction { get; init; } = true;

    /// <summary>Run Resort / RestaurantMenu extraction concurrently with call D and await it before the response.</summary>
    public bool DeferResortAndMenuExtraction { get; init; } = true;

    /// <summary>Skip the package follow-up question (call C) on turns that never read it.</summary>
    public bool SkipUnusedPackageFollowUp { get; init; } = true;
}

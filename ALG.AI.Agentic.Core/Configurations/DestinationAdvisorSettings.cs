namespace ALG.AI.Agentic.Core;

/// <summary>
/// The AI destination advisor (spec 0009). Every key is optional; the defaults below apply when the
/// "DestinationAdvisor" section is absent.
/// </summary>
public sealed class DestinationAdvisorSettings
{
    public const string SectionName = "DestinationAdvisor";

    /// <summary>
    /// Recommend destinations, with reasons, when the guest has not named one. The rollback switch:
    /// off, the destination question is generated exactly as before.
    /// </summary>
    public bool Enabled { get; init; } = true;

    /// <summary>How long a destination turn waits for the advisor before showing the full destination list.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(4);
}

namespace ALG.AI.Agentic.Core;

/// <summary>
/// The AI advisor reply on package results (spec 0007). Every key is optional; the defaults below
/// apply when the "PackageAdvisor" section is absent.
/// </summary>
public sealed class PackageAdvisorSettings
{
    public const string SectionName = "PackageAdvisor";

    /// <summary>Open every package result with an advisor reply. The rollback switch for the reply.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>How long a results turn waits for the advisor before using the summary.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(5);
}

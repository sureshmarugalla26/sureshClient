namespace ALG.AI.Agentic.Core;

/// <summary>Package search switches. Every key is optional; the defaults apply when the section is absent.</summary>
public sealed class PackageSearchSettings
{
    public const string SectionName = "PackageSearch";

    /// <summary>
    /// Show and offer departures that have already left, and search a month by name in any year.
    /// For Local testing on stale inventory only (the dev data ends before today): never in a real
    /// environment, where a guest must not be offered a trip in the past.
    /// </summary>
    public bool IncludePastDepartures { get; init; }
}

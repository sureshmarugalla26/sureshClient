namespace ALG.AI.Agentic.Core;

/// <summary>
/// Who-is-travelling switches (spec 0007). Every key is optional; the defaults below apply when the
/// "TripParty" section is absent.
/// </summary>
public sealed class TripPartySettings
{
    public const string SectionName = "TripParty";

    /// <summary>Ask who is travelling, once, before the first search. The rollback switch for the question.</summary>
    public bool Ask { get; init; } = true;

    /// <summary>
    /// How long a party read may run, timed from when the read starts (with the speculative extraction,
    /// or at the top of the package build); a read still running then counts as nothing read.
    /// </summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Adds <c>X-Debug-Party: &lt;Party|none&gt;;&lt;Occasion|none&gt;</c> to <c>/chat</c> responses, for the
    /// AC30 evaluation only. Off by default; on only in <c>appsettings.Local.json</c>, never elsewhere.
    /// </summary>
    public bool DiagnosticHeader { get; init; }
}

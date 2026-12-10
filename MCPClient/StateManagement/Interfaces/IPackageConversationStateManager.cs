

using MCPClient.API.StateManagement.Models;


namespace MCPClient.API.StateManagement.Interfaces;
public interface IPackageConversationStateManager
{
    /// <summary>
    /// Delegates to the full overload with <see cref="ExtractCurrentAsync"/> and
    /// <see cref="PackageFollowUpPolicy.Always"/>.
    /// </summary>
    Task<PackageConversationState> BuildStateAsync(
        string sessionId,
        string userPrompt,
        string origin,
        CancellationToken cancellationToken = default);

    /// <summary>Call B for <paramref name="userPrompt"/> alone; reads and writes no conversation state.</summary>
    Task<PackageExtractionResult> ExtractCurrentAsync(
        string userPrompt,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Plans and starts this turn's party read from the stored state, exactly as
    /// <see cref="BuildStateAsync(string, string, string, Task{PackageExtractionResult}, PackageFollowUpPolicy, bool, bool, bool, CancellationToken)"/>
    /// would, so it overlaps intent detection (spec 0007 section 4.3). The build adopts it for the same
    /// session and prompt. Disposing the result cancels and observes a run the build did not adopt; it is
    /// a no-op once adopted.
    /// </summary>
    IDisposable PrestartPartyRead(
        string sessionId,
        string userPrompt,
        bool readParty,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Merges the awaited <paramref name="currentExtraction"/> into the session's package state and
    /// generates the follow-up question as <paramref name="followUpPolicy"/> says (spec 0003 C2).
    /// <paramref name="readParty"/> false skips reading who is travelling (control answers and
    /// PowerReview turns, spec 0007). <paramref name="adviseDestination"/> false keeps the destination
    /// advisor out of the turn (a requested control or a PowerReview turn, spec 0009): call C runs as before.
    /// <paramref name="readHolidays"/> false keeps a holiday in the message from setting the dates (Spec 0015:
    /// the guest picked a departure date on the calendar, and that pick wins).
    /// </summary>
    Task<PackageConversationState> BuildStateAsync(
        string sessionId,
        string userPrompt,
        string origin,
        Task<PackageExtractionResult> currentExtraction,
        PackageFollowUpPolicy followUpPolicy,
        bool readParty = true,
        bool adviseDestination = true,
        bool readHolidays = true,
        CancellationToken cancellationToken = default);
}

using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Interfaces;

/// <summary>Reads who is travelling, and why, from what the guest says (spec 0007 section 4.3).</summary>
public interface ITripPartyReader
{
    /// <summary>Null when nothing could be read (a model error). Caller cancellation propagates.</summary>
    Task<TripPartyRead?> ReadAsync(TripPartyContext context, CancellationToken cancellationToken = default);
}

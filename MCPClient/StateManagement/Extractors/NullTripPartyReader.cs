using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Extractors;

/// <summary>Reads nothing: the party reader when none is configured.</summary>
public sealed class NullTripPartyReader : ITripPartyReader
{
    public static readonly NullTripPartyReader Instance = new();

    public Task<TripPartyRead?> ReadAsync(TripPartyContext context, CancellationToken cancellationToken = default)
        => Task.FromResult<TripPartyRead?>(null);
}

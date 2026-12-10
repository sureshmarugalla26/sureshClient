using MCPClient.API.Services.Advisor;

namespace MCPClient.API.Interfaces;

/// <summary>Writes the advisor reply that opens a package result (spec 0007 section 4.7).</summary>
public interface IPackageAdvisor
{
    /// <summary>
    /// The checked reply, or null when there is none to show (a timeout, a model error or a failed
    /// check): the caller then uses the deterministic summary. Caller cancellation propagates.
    /// </summary>
    Task<string?> AdviseAsync(AdvisorInput input, CancellationToken cancellationToken = default);
}

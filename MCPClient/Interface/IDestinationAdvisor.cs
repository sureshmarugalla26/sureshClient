using MCPClient.API.Services.Advisor;

namespace MCPClient.API.Interfaces;

/// <summary>Recommends where to go, with a reason each, when the guest has not named a destination (spec 0009).</summary>
public interface IDestinationAdvisor
{
    /// <summary>
    /// The checked advice, or null when there is none to show (a timeout, a model error or a failed
    /// check): the caller then shows the full destination list. Caller cancellation propagates.
    /// </summary>
    Task<DestinationAdvice?> AdviseAsync(DestinationContext context, CancellationToken cancellationToken = default);
}

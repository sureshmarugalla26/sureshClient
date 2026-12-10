using MCPClient.API.Interfaces;

namespace MCPClient.API.Services.Advisor;

/// <summary>Gives no advice: the destination advisor when none is configured (the full list is shown).</summary>
public sealed class NullDestinationAdvisor : IDestinationAdvisor
{
    public static readonly NullDestinationAdvisor Instance = new();

    public Task<DestinationAdvice?> AdviseAsync(DestinationContext context, CancellationToken cancellationToken = default)
        => Task.FromResult<DestinationAdvice?>(null);
}

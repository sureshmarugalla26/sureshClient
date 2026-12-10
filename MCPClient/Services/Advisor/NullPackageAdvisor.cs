using MCPClient.API.Interfaces;

namespace MCPClient.API.Services.Advisor;

/// <summary>Writes no advice: the advisor when none is configured.</summary>
public sealed class NullPackageAdvisor : IPackageAdvisor
{
    public static readonly NullPackageAdvisor Instance = new();

    public Task<string?> AdviseAsync(AdvisorInput input, CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);
}

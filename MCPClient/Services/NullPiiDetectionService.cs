using MCPClient.API.Interfaces;

namespace MCPClient.API.Services;

/// <summary>Spec 0013: the PII check when <c>PiiDetection:Enabled</c> is false. Never finds PII and makes no call.</summary>
public sealed class NullPiiDetectionService : IPiiDetectionService
{
    public Task<bool> ContainsPiiAsync(string text, CancellationToken cancellationToken = default) => Task.FromResult(false);
}

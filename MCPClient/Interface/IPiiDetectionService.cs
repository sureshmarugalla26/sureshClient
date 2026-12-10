namespace MCPClient.API.Interfaces;

/// <summary>Spec 0013: whether a guest prompt carries PII, checked before it reaches any model or history.</summary>
public interface IPiiDetectionService
{
    /// <summary>
    /// True when the text holds a configured PII category at or above the minimum confidence. Fails open:
    /// any service problem (timeout, network, non-2xx, unparsable reply, document errors with no hit)
    /// returns false with a Warning that never includes the text or entities. Throws only
    /// <see cref="OperationCanceledException"/>, and only when <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    Task<bool> ContainsPiiAsync(string text, CancellationToken cancellationToken = default);
}

using MCPClient.API.Intent.Models;

namespace MCPClient.API.Interfaces;

/// <summary>
/// Spec 0013 section 4.6: the safety gate's focused service-topic classifier, the second topic source after
/// the deterministic rules. It also flags an unsafe request.
/// </summary>
public interface IServiceTopicClassifier
{
    /// <summary>
    /// The topic of <paramref name="message"/>, <see cref="ServiceTopic.None"/> when there is none, or null
    /// when the model could not answer (timeout, error, bad JSON; logged as a Warning without the text).
    /// Throws only <see cref="OperationCanceledException"/>, and only when <paramref name="cancellationToken"/>
    /// is cancelled.
    /// </summary>
    Task<ServiceTopic?> ClassifyAsync(string message, CancellationToken cancellationToken = default);
}

using ALG.AI.Agentic.Core;
using MCPClient.API.Interfaces;
using Microsoft.Extensions.Options;

namespace MCPClient.API.Services;

/// <summary>
/// Spec 0013 section 4.6: the PII check the safety gate uses. The offline <see cref="BuiltInPiiDetector"/>
/// runs first (unless <c>PiiDetection:BuiltInEnabled</c> is false); Azure Language is asked only when it
/// found nothing. The Azure part is <see cref="PiiDetectionService"/> or <see cref="NullPiiDetectionService"/>.
/// </summary>
public sealed class CompositePiiDetectionService : IPiiDetectionService
{
    private readonly bool _builtInEnabled;

    public CompositePiiDetectionService(IPiiDetectionService azure, IOptions<PiiDetectionSettings> options)
    {
        ArgumentNullException.ThrowIfNull(azure);
        ArgumentNullException.ThrowIfNull(options);

        Azure = azure;
        _builtInEnabled = options.Value.BuiltInEnabled;
    }

    /// <summary>The Azure Language part: the real service when enabled, otherwise the null one.</summary>
    public IPiiDetectionService Azure { get; }

    public Task<bool> ContainsPiiAsync(string text, CancellationToken cancellationToken = default)
    {
        if (_builtInEnabled && BuiltInPiiDetector.Contains(text))
        {
            return Task.FromResult(true);
        }

        return Azure.ContainsPiiAsync(text, cancellationToken);
    }
}

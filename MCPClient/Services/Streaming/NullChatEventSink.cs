namespace MCPClient.API.Services.Streaming;

/// <summary>
/// Discards every event. Used by <c>prompt</c>; create one per call, because the base class holds
/// per-turn state.
/// </summary>
public sealed class NullChatEventSink : ChatEventSinkBase
{
    public override bool IsStreaming => false;

    protected override Task WriteAsync(string name, object payload, bool terminal, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}

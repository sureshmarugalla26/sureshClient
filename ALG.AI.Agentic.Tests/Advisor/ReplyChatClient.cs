using Microsoft.Extensions.AI;

namespace ALG.AI.Agentic.Tests.Advisor;

/// <summary>
/// An <see cref="IChatClient"/> that answers every call with a fixed reply (or runs a handler),
/// recording the messages and options it was given.
/// </summary>
public sealed class ReplyChatClient : IChatClient
{
    private readonly Func<CancellationToken, Task<string>> _reply;

    public ReplyChatClient(string reply)
        : this(_ => Task.FromResult(reply))
    {
    }

    public ReplyChatClient(Func<CancellationToken, Task<string>> reply)
    {
        _reply = reply;
    }

    public List<IList<ChatMessage>> Calls { get; } = new();

    public ChatOptions? Options { get; private set; }

    public IList<ChatMessage> LastMessages => Calls[^1];

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Calls.Add(messages.ToList());
        Options = options;

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, await _reply(cancellationToken)));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

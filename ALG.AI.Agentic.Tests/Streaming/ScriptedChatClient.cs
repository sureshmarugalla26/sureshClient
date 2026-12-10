using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// Inner chat client with one scripted list of updates per call. Call N (streaming or not) plays
/// script N; <see cref="GetResponseAsync"/> returns <c>ToChatResponse()</c> of the same updates.
/// </summary>
public sealed class ScriptedChatClient : IChatClient
{
    private readonly IReadOnlyList<IReadOnlyList<ChatResponseUpdate>> _scripts;
    private readonly Action<int, int>? _beforeStreamedUpdate;
    private readonly Func<int, int, CancellationToken, Task>? _gate;
    private int _nextScript;

    /// <param name="scripts">One list of updates per call.</param>
    /// <param name="beforeStreamedUpdate">
    /// Called with (call index, update index) before each streamed update, and with (call index, 0)
    /// on a non-streaming call; may cancel a token or throw.
    /// </param>
    /// <param name="gate">
    /// Awaited with (call index, update index) before each streamed update, after
    /// <paramref name="beforeStreamedUpdate"/>: pauses a streamed call D (spec 0003 AC18).
    /// </param>
    public ScriptedChatClient(
        IReadOnlyList<IReadOnlyList<ChatResponseUpdate>> scripts,
        Action<int, int>? beforeStreamedUpdate = null,
        Func<int, int, CancellationToken, Task>? gate = null)
    {
        _scripts = scripts;
        _beforeStreamedUpdate = beforeStreamedUpdate;
        _gate = gate;
    }

    public int StreamingCalls { get; private set; }

    public int ResponseCalls { get; private set; }

    /// <summary>The messages of the latest call (test-only; spec 0010 asserts on call D's input).</summary>
    public IReadOnlyList<ChatMessage> LastMessages { get; private set; } = Array.Empty<ChatMessage>();

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ResponseCalls++;
        LastMessages = messages.ToList();
        var callIndex = _nextScript;
        var script = NextScript();
        _beforeStreamedUpdate?.Invoke(callIndex, 0);
        return Task.FromResult(script.ToChatResponse());
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        StreamingCalls++;
        LastMessages = messages.ToList();
        var callIndex = _nextScript;
        var updateIndex = 0;

        foreach (var update in NextScript())
        {
            _beforeStreamedUpdate?.Invoke(callIndex, updateIndex);

            if (_gate is not null)
            {
                await _gate(callIndex, updateIndex, cancellationToken);
            }

            updateIndex++;
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private IReadOnlyList<ChatResponseUpdate> NextScript()
    {
        if (_nextScript >= _scripts.Count)
        {
            throw new InvalidOperationException($"No script for call {_nextScript + 1}.");
        }

        return _scripts[_nextScript++];
    }
}

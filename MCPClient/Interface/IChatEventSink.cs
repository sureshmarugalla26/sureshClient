using MCPClient.API.Services.Streaming;

namespace MCPClient.API.Interfaces;

/// <summary>
/// Receives the progress, text and data events of one chat turn.
/// <c>prompt</c> uses a no-op sink; <c>api/chat/stream</c> writes them as Server-Sent Events.
/// </summary>
public interface IChatEventSink
{
    /// <summary>True when events actually reach a client (the SSE endpoint).</summary>
    bool IsStreaming { get; }

    /// <summary>True once at least one non-empty <c>delta</c> has been sent this turn (not by <see cref="AnswerStartingAsync"/>).</summary>
    bool HasSentDelta { get; }

    /// <summary>True once a write has failed; every later write is a no-op.</summary>
    bool IsFaulted { get; }

    Task StatusAsync(string step, string? tool, CancellationToken cancellationToken);

    /// <summary>
    /// Ignores empty text and sends <c>status answering</c> and the <c>answer</c> step before the
    /// first delta, unless <see cref="AnswerStartingAsync"/> already has.
    /// </summary>
    Task DeltaAsync(string text, CancellationToken cancellationToken);

    /// <summary>
    /// Sends <c>status answering</c> and the <c>answer</c> step running, once per turn, ahead of text
    /// that takes time to write (spec 0007). It does not set <see cref="HasSentDelta"/>.
    /// </summary>
    Task AnswerStartingAsync(CancellationToken cancellationToken);

    Task EventAsync(string name, object payload, CancellationToken cancellationToken);

    /// <summary>Writes the terminal <c>done</c> or <c>error</c> event; nothing is written after it.</summary>
    Task CompleteAsync(string name, object payload, CancellationToken cancellationToken);

    /// <summary>Every step started this turn, in start order, with its latest state (a snapshot).</summary>
    IReadOnlyList<ChatStep> Steps { get; }

    /// <summary>Sends <c>step … running</c>. A no-op for an id already started this turn.</summary>
    Task StepStartedAsync(string id, string kind, ChatStepDetail? detail, CancellationToken cancellationToken);

    /// <summary>
    /// Sends <c>step … done</c> with the elapsed time; a null detail keeps the start detail. A no-op
    /// for an unknown or already-done id.
    /// </summary>
    Task StepCompletedAsync(string id, ChatStepDetail? detail, CancellationToken cancellationToken);

    /// <summary>Completes every step still running, in start order, keeping its start detail.</summary>
    Task CompleteOpenStepsAsync(CancellationToken cancellationToken);
}

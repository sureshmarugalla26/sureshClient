using MCPClient.API.Interfaces;

namespace MCPClient.API.Services.Streaming;

/// <summary>
/// Shared <see cref="IChatEventSink"/> rules: empty deltas are ignored, <c>status answering</c> and
/// the <c>answer</c> step are sent exactly once - by <see cref="AnswerStartingAsync"/>, or before the
/// first delta when that was not called - and the turn's steps are tracked.
/// Step tracking is per turn, in memory, independent of whether a write succeeds, and not
/// thread-safe: call the step methods only from the turn's sequential flow.
/// </summary>
public abstract class ChatEventSinkBase : IChatEventSink
{
    private readonly TimeProvider _timeProvider;
    private readonly List<TrackedStep> _steps = new();
    private bool _answerStarted;

    protected ChatEventSinkBase(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public abstract bool IsStreaming { get; }

    public bool HasSentDelta { get; protected set; }

    public bool IsFaulted { get; protected set; }

    public IReadOnlyList<ChatStep> Steps => _steps.Select(s => s.Current).ToArray();

    public Task StatusAsync(string step, string? tool, CancellationToken cancellationToken)
    {
        return WriteAsync("status", new { step, tool }, false, cancellationToken);
    }

    public async Task DeltaAsync(string text, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        await AnswerStartingAsync(cancellationToken);

        await WriteAsync("delta", new { text }, false, cancellationToken);

        HasSentDelta = true;
    }

    /// <summary>
    /// Sends <c>status answering</c> and the <c>answer</c> step running, once. Does not touch
    /// <see cref="HasSentDelta"/>: that stays false until a real delta is written.
    /// </summary>
    public async Task AnswerStartingAsync(CancellationToken cancellationToken)
    {
        if (_answerStarted)
        {
            return;
        }

        _answerStarted = true;

        await StatusAsync("answering", null, cancellationToken);
        await StepStartedAsync(ChatStepKinds.AnswerId, ChatStepKinds.Answer, null, cancellationToken);
    }

    public Task EventAsync(string name, object payload, CancellationToken cancellationToken)
    {
        return WriteAsync(name, payload, false, cancellationToken);
    }

    public Task CompleteAsync(string name, object payload, CancellationToken cancellationToken)
    {
        return WriteAsync(name, payload, true, cancellationToken);
    }

    public Task StepStartedAsync(string id, string kind, ChatStepDetail? detail, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentException.ThrowIfNullOrEmpty(kind);

        if (Find(id) is not null)
        {
            return Task.CompletedTask;
        }

        var step = new TrackedStep(
            _timeProvider.GetTimestamp(),
            detail,
            new ChatStep(id, kind, ChatStepKinds.Running, null, detail));

        _steps.Add(step);

        return EventAsync("step", step.Current, cancellationToken);
    }

    public Task StepCompletedAsync(string id, ChatStepDetail? detail, CancellationToken cancellationToken)
    {
        var step = Find(id);

        if (step is null || step.Current.State == ChatStepKinds.Done)
        {
            return Task.CompletedTask;
        }

        var elapsed = _timeProvider.GetElapsedTime(step.StartTimestamp, _timeProvider.GetTimestamp());
        var elapsedMs = Math.Max(0, elapsed.Ticks / TimeSpan.TicksPerMillisecond);

        step.Current = step.Current with
        {
            State = ChatStepKinds.Done,
            ElapsedMs = elapsedMs,
            Detail = detail ?? step.StartDetail
        };

        return EventAsync("step", step.Current, cancellationToken);
    }

    public async Task CompleteOpenStepsAsync(CancellationToken cancellationToken)
    {
        var open = _steps
            .Where(s => s.Current.State != ChatStepKinds.Done)
            .Select(s => s.Current.Id)
            .ToList();

        foreach (var id in open)
        {
            await StepCompletedAsync(id, null, cancellationToken);
        }
    }

    protected abstract Task WriteAsync(string name, object payload, bool terminal, CancellationToken cancellationToken);

    private TrackedStep? Find(string? id) =>
        _steps.FirstOrDefault(s => string.Equals(s.Current.Id, id, StringComparison.Ordinal));

    private sealed class TrackedStep
    {
        public TrackedStep(long startTimestamp, ChatStepDetail? startDetail, ChatStep current)
        {
            StartTimestamp = startTimestamp;
            StartDetail = startDetail;
            Current = current;
        }

        public long StartTimestamp { get; }

        public ChatStepDetail? StartDetail { get; }

        public ChatStep Current { get; set; }
    }
}

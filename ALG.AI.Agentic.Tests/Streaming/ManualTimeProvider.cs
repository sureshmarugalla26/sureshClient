namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// A <see cref="TimeProvider"/> whose timestamp and wall clock move only when <see cref="Advance"/>
/// is called. Hand-written (spec 0002 §6); one timestamp tick is one <see cref="TimeSpan"/> tick.
/// Spec 0003 extends it with <see cref="GetUtcNow"/>, driven by the same clock.
/// </summary>
public sealed class ManualTimeProvider : TimeProvider
{
    /// <summary>The wall-clock time at timestamp zero.</summary>
    public static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private long _timestamp;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _timestamp);

    public override DateTimeOffset GetUtcNow() => Start.AddTicks(Interlocked.Read(ref _timestamp));

    public void Advance(TimeSpan by)
    {
        if (by < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(by));
        }

        Interlocked.Add(ref _timestamp, by.Ticks);
    }
}

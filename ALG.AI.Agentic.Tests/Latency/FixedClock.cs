namespace ALG.AI.Agentic.Tests.Latency;

/// <summary>
/// The date every state-manager test runs on. The state managers read today to roll past dates
/// forward and to offer bookable months, so a real clock would turn the fixed 2026 dates in these
/// tests into past ones as the calendar moves on.
/// </summary>
public sealed class FixedClock : TimeProvider
{
    public static readonly DateOnly Today = new(2026, 10, 14);

    public static readonly FixedClock Instance = new();

    public override DateTimeOffset GetUtcNow() => new(Today.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
}

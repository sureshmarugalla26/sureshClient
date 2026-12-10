using Microsoft.Extensions.AI;

namespace MCPClient.Services.Telemetry
{
    /// <summary>
    /// The model tokens one chat turn has used so far, summed over every model call in it (topic gate,
    /// intent, extraction, follow-up questions, answer). The chat client is a singleton, so the turn's
    /// total flows with the request's async context: <see cref="Begin"/> at the start of a turn, and
    /// every call awaited from it (parallel ones included) adds to the same total. Outside a turn
    /// nothing is counted and the totals read 0.
    /// </summary>
    public static class TurnTokenUsage
    {
        private static readonly AsyncLocal<Totals?> Current = new();

        /// <summary>Starts counting for this turn; the totals start at 0.</summary>
        public static void Begin() => Current.Value = new Totals();

        /// <summary>Input (prompt) tokens used so far this turn.</summary>
        public static int InputTokens => Current.Value is { } totals ? ToInt(Interlocked.Read(ref totals.Input)) : 0;

        /// <summary>Output (completion) tokens used so far this turn.</summary>
        public static int OutputTokens => Current.Value is { } totals ? ToInt(Interlocked.Read(ref totals.Output)) : 0;

        /// <summary>Adds one model call's usage to the turn; ignored outside a turn or with no usage.</summary>
        public static void Add(UsageDetails? usage)
        {
            if (usage is null || Current.Value is not { } totals)
            {
                return;
            }

            Interlocked.Add(ref totals.Input, Math.Max(usage.InputTokenCount ?? 0, 0));
            Interlocked.Add(ref totals.Output, Math.Max(usage.OutputTokenCount ?? 0, 0));
        }

        private static int ToInt(long value) => (int)Math.Min(value, int.MaxValue);

        private sealed class Totals
        {
            public long Input;
            public long Output;
        }
    }
}

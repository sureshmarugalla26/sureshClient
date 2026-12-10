using System.Collections.Concurrent;
using System.Diagnostics;
using ALG.AI.Agentic.Core;
using MCPClient.API.Interfaces;

namespace MCPClient.API.Services.Diagnostics;

/// <summary>
/// Thread-safe <see cref="ITurnTimings"/>: each measured step gets a <see cref="Stopwatch"/> and a
/// <c>Shelly.TurnStep</c> activity. Registered Scoped, so one instance covers one request.
/// </summary>
public sealed class TurnTimings : ITurnTimings
{
    private static readonly ActivitySource ActivitySource = new(Constants.ACTIVITY_SOURCE_NAME);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private long _order;

    public IDisposable Measure(string step)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(step);

        var activity = ActivitySource.StartActivity(Constants.TURNSTEPACTIVITY, ActivityKind.Internal);
        activity?.SetTag(Constants.TURNSTEP, step);

        return new Measurement(this, step, activity);
    }

    public void Mark(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        GetEntry(key).Value = value;
    }

    public string Format()
    {
        return string.Join(
            ";",
            _entries
                .OrderBy(e => e.Value.Order)
                .Select(e => $"{e.Key}={e.Value.Render()}"));
    }

    private Entry GetEntry(string key) =>
        _entries.GetOrAdd(key, _ => new Entry(Interlocked.Increment(ref _order)));

    private sealed class Entry
    {
        private long _elapsedTicks;
        private volatile string? _value;

        public Entry(long order)
        {
            Order = order;
        }

        public long Order { get; }

        public string? Value
        {
            set => _value = value;
        }

        public void Add(TimeSpan elapsed) => Interlocked.Add(ref _elapsedTicks, elapsed.Ticks);

        public string Render() =>
            _value ?? (Interlocked.Read(ref _elapsedTicks) / TimeSpan.TicksPerMillisecond).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class Measurement : IDisposable
    {
        private readonly TurnTimings _owner;
        private readonly string _step;
        private readonly Activity? _activity;
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private int _disposed;

        public Measurement(TurnTimings owner, string step, Activity? activity)
        {
            _owner = owner;
            _step = step;
            _activity = activity;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _stopwatch.Stop();
            _owner.GetEntry(_step).Add(_stopwatch.Elapsed);
            _activity?.Stop();
        }
    }
}

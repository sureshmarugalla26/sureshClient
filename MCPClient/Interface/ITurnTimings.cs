namespace MCPClient.API.Interfaces;

/// <summary>
/// Per-turn step timings and marks, written as one "Shelly turn timing" log line (spec 0003 §4.3).
/// Thread-safe; it is not an <see cref="IChatEventSink"/> and sends nothing to the client.
/// </summary>
public interface ITurnTimings
{
    /// <summary>Starts timing <paramref name="step"/>; disposing records the elapsed time. A repeated step accumulates.</summary>
    IDisposable Measure(string step);

    /// <summary>Records <paramref name="key"/>=<paramref name="value"/>; a later mark replaces an earlier one.</summary>
    void Mark(string key, string value);

    /// <summary>The steps and marks in first-recorded order, as <c>key=value;key=value</c>.</summary>
    string Format();
}

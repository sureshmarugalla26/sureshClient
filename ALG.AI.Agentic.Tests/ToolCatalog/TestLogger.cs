using Microsoft.Extensions.Logging;

namespace ALG.AI.Agentic.Tests.ToolCatalog;

/// <summary>Records every log entry (all levels), thread-safely.</summary>
public sealed class TestLogger<T> : ILogger<T>
{
    private readonly List<TestLogEntry> _entries = new();

    public IReadOnlyList<TestLogEntry> Entries
    {
        get
        {
            lock (_entries)
            {
                return _entries.ToList();
            }
        }
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (_entries)
        {
            _entries.Add(new TestLogEntry(logLevel, formatter(state, exception), exception));
        }
    }
}

public sealed record TestLogEntry(LogLevel Level, string Message, Exception? Exception);

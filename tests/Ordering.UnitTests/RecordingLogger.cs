namespace eShop.Ordering.UnitTests;

/// <summary>
/// A logger that keeps what was logged, so a test can assert on the security signal
/// (level, rendered message and structured values) rather than on a mock call.
/// </summary>
public sealed class RecordingLogger<T> : ILogger<T>
{
    private readonly List<LogEntry> _entries = [];

    public IReadOnlyList<LogEntry> Entries => _entries;

    public IEnumerable<LogEntry> Warnings => _entries.Where(e => e.Level == LogLevel.Warning);

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
    {
        var values = state is IEnumerable<KeyValuePair<string, object>> pairs
            ? pairs.Where(p => p.Key != "{OriginalFormat}").ToDictionary(p => p.Key, p => p.Value)
            : [];

        _entries.Add(new LogEntry(logLevel, formatter(state, exception), values));
    }
}

public sealed record LogEntry(LogLevel Level, string Message, IReadOnlyDictionary<string, object> Values);

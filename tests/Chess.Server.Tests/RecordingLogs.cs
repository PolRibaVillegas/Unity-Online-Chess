using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Chess.Server.Tests;

/// <summary>Keeps what the server logs, so a test can check it. Register it as an <see cref="ILoggerProvider"/>.</summary>
internal sealed class RecordingLogs : ILoggerProvider
{
    private readonly ConcurrentQueue<(LogLevel Level, string Text)> _entries = new();

    public IReadOnlyList<string> At(LogLevel level) =>
        _entries.Where(entry => entry.Level == level).Select(entry => entry.Text).ToList();

    /// <summary>Error and Critical, which mean that the server itself failed.</summary>
    public IReadOnlyList<string> Failures =>
        _entries.Where(entry => entry.Level >= LogLevel.Error).Select(entry => entry.Text).ToList();

    public ILogger CreateLogger(string categoryName) => new Logger(_entries);

    public void Dispose()
    {
    }

    private sealed class Logger(ConcurrentQueue<(LogLevel, string)> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            entries.Enqueue((logLevel, formatter(state, exception) + (exception == null ? "" : "\n" + exception)));
    }
}

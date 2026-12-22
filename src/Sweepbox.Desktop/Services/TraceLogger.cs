using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Sweepbox.Desktop.Services;

/// <summary>
/// Sends NetSparkle's log to Trace, so updater messages keep landing in logs/sweepbox.log
/// with a "netsparkle:" prefix. NetSparkle 4 logs nothing unless it is given a logger.
/// </summary>
internal sealed class TraceLogger(string prefix) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel)) return;
        var message = formatter(state, exception);
        if (exception is not null) message += Environment.NewLine + exception;
        Trace.WriteLine($"[{DateTime.Now:yyyy-MM-ddTHH:mm:ss}] {prefix}: {message}");
    }
}

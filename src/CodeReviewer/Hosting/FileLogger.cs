using System.Globalization;

namespace CodeReviewer.Hosting;

/// <summary>Writes entries like the console does, with the date.</summary>
internal sealed class FileLogger(LogFileWriter writer, LogTextFormatter formatter, TimeProvider timeProvider) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> messageFormatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        string text = formatter.Format(messageFormatter(state, exception), exception);
        string time = timeProvider.GetLocalNow().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        writer.WriteLine($"{time} {LogTextFormatter.GetPrefix(logLevel)}{text}");
    }
}

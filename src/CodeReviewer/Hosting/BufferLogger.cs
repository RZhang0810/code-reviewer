namespace CodeReviewer.Hosting;

internal sealed class BufferLogger(LogBuffer buffer, LogTextFormatter formatter, TimeProvider timeProvider) : ILogger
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
        if (IsEnabled(logLevel))
        {
            string text = formatter.Format(messageFormatter(state, exception), exception);
            buffer.Add(new LogLine(timeProvider.GetLocalNow(), logLevel, text, eventId));
        }
    }
}

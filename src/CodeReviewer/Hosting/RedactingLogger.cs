namespace CodeReviewer.Hosting;

internal sealed class RedactingLogger(ILogger inner, LogTextFormatter formatter) : ILogger
{
    /// <summary>Scopes can hold values that were not redacted, so they are not passed on.</summary>
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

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
            inner.Log(logLevel, eventId, text, exception: null, static (value, _) => value);
        }
    }
}

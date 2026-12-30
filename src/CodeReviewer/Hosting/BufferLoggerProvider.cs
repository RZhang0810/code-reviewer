namespace CodeReviewer.Hosting;

internal sealed class BufferLoggerProvider(LogBuffer buffer, LogTextFormatter formatter, TimeProvider timeProvider)
    : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new BufferLogger(buffer, formatter, timeProvider);

    public void Dispose()
    {
        // The buffer holds only memory.
    }
}

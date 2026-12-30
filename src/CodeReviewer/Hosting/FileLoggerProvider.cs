namespace CodeReviewer.Hosting;

internal sealed class FileLoggerProvider(LogFileWriter writer, LogTextFormatter formatter, TimeProvider timeProvider)
    : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new FileLogger(writer, formatter, timeProvider);

    public void Dispose() => writer.Dispose();
}

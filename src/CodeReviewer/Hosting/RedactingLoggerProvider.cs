namespace CodeReviewer.Hosting;

/// <summary>Gives another provider only short text without secrets. Exceptions are part of that text.</summary>
internal sealed class RedactingLoggerProvider(ILoggerProvider inner, LogTextFormatter formatter) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new RedactingLogger(inner.CreateLogger(categoryName), formatter);

    public void Dispose() => inner.Dispose();
}

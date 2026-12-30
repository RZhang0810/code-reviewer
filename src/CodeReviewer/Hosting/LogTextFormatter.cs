using CodeReviewer.Secrets;

namespace CodeReviewer.Hosting;

/// <summary>Turns a log entry into one short line without secrets.</summary>
internal sealed class LogTextFormatter(IServiceProvider services, bool includeStackTraces)
{
    private const int MaxMessageLength = 1000;
    private const int MaxExceptionLength = 600;
    private const int MaxExceptionDepth = 5;

    // Resolved on first use. The logging system is still being built when this object is created, and the redactor may
    // need a logger itself.
    private readonly Lazy<ISecretRedactor> _redactor = new(services.GetRequiredService<ISecretRedactor>);

    /// <summary>Names the level only when it needs attention.</summary>
    public static string GetPrefix(LogLevel level) => level switch
    {
        LogLevel.Warning => "warn: ",
        LogLevel.Error => "error: ",
        LogLevel.Critical => "critical: ",
        _ => string.Empty
    };

    public string Format(string? message, Exception? exception)
    {
        string text = _redactor.Value.Summarize(message, MaxMessageLength);
        if (exception is null)
        {
            return text;
        }

        string line = $"{text} [{Describe(exception)}]".TrimStart();
        return includeStackTraces && exception.StackTrace is string trace
            ? line + Environment.NewLine + _redactor.Value.Redact(trace)
            : line;
    }

    private string Describe(Exception exception)
    {
        List<string> parts = [];
        for (Exception? current = exception;
            current is not null && parts.Count < MaxExceptionDepth;
            current = current.InnerException)
        {
            parts.Add($"{current.GetType().Name}: {current.Message}");
        }

        return _redactor.Value.Summarize(string.Join(" <- ", parts), MaxExceptionLength);
    }
}

using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

namespace CodeReviewer.Hosting;

/// <summary>Writes the local time and the message on one line.</summary>
internal sealed class CompactConsoleFormatter(LogTextFormatter formatter, TimeProvider timeProvider)
    : ConsoleFormatter(FormatterName)
{
    public const string FormatterName = "compact";

    public override void Write<TState>(
        in LogEntry<TState> logEntry,
        IExternalScopeProvider? scopeProvider,
        TextWriter textWriter)
    {
        string text = formatter.Format(logEntry.Formatter(logEntry.State, logEntry.Exception), logEntry.Exception);
        string time = timeProvider.GetLocalNow().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        textWriter.WriteLine($"{time} {LogTextFormatter.GetPrefix(logEntry.LogLevel)}{text}");
    }
}

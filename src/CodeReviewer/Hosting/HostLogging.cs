using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Logging.EventLog;

namespace CodeReviewer.Hosting;

/// <summary>
/// Sends log entries to the console, to the dashboard and a log file while the dashboard owns the console, or to a log
/// file and the Windows event log when running as a service. Every provider added here removes secrets first.
/// </summary>
internal static class HostLogging
{
    /// <summary>Category for messages of the host itself.</summary>
    public const string Category = "CodeReviewer.Host";

    /// <summary>Also the service name, so the events are easy to find.</summary>
    public const string EventSource = "CodeReviewer";

    /// <summary>Folder in the data directory for the log files of the service and the dashboard.</summary>
    public const string LogDirectoryName = "logs";

    /// <summary>Commands print their own results, so only problems are logged, and to standard error.</summary>
    public static IServiceCollection AddCommandLogging(this IServiceCollection services, AppPaths paths) =>
        AddLogging(services, paths, LogLevel.Warning, consoleErrorThreshold: LogLevel.Trace, HostDisplay.Lines);

    public static IServiceCollection AddHostLogging(this IServiceCollection services, AppPaths paths, HostDisplay display) =>
        AddLogging(
            services,
            paths,
            display == HostDisplay.VerboseLines ? LogLevel.Debug : LogLevel.Information,
            consoleErrorThreshold: LogLevel.None,
            display);

    private static IServiceCollection AddLogging(
        IServiceCollection services,
        AppPaths paths,
        LogLevel minimumLevel,
        LogLevel consoleErrorThreshold,
        HostDisplay display)
    {
        bool includeStackTraces = minimumLevel <= LogLevel.Debug;
        services.AddSingleton(provider => new LogTextFormatter(provider, includeStackTraces));
        return services.AddLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(minimumLevel);

            // Covers ASP.NET Core and HttpClient, which would otherwise log every request.
            logging.AddFilter("Microsoft", LogLevel.Warning);
            logging.AddFilter("System", LogLevel.Warning);
            if (WindowsServiceHelpers.IsWindowsService())
            {
                AddFile(logging, paths);
                AddEventLog(logging);
            }
            else if (display == HostDisplay.Dashboard)
            {
                AddFile(logging, paths);
                AddBuffer(logging);
            }
            else
            {
                AddConsole(logging, consoleErrorThreshold);
            }
        });
    }

    private static void AddConsole(ILoggingBuilder logging, LogLevel errorThreshold)
    {
        logging.AddConsoleFormatter<CompactConsoleFormatter, ConsoleFormatterOptions>();
        logging.AddConsole(options =>
        {
            options.FormatterName = CompactConsoleFormatter.FormatterName;
            options.LogToStandardErrorThreshold = errorThreshold;
        });
    }

    private static void AddBuffer(ILoggingBuilder logging) =>
        logging.Services.AddSingleton<ILoggerProvider>(provider => new BufferLoggerProvider(
            provider.GetRequiredService<LogBuffer>(),
            provider.GetRequiredService<LogTextFormatter>(),
            provider.GetRequiredService<TimeProvider>()));

    private static void AddFile(ILoggingBuilder logging, AppPaths paths)
    {
        logging.Services.AddSingleton<ILoggerProvider>(provider => new FileLoggerProvider(
            new LogFileWriter(paths.DataDirectory, provider.GetRequiredService<TimeProvider>()),
            provider.GetRequiredService<LogTextFormatter>(),
            provider.GetRequiredService<TimeProvider>()));
    }

    private static void AddEventLog(ILoggingBuilder logging) =>
        logging.Services.AddSingleton<ILoggerProvider>(provider => new RedactingLoggerProvider(
            CreateEventLogProvider(),
            provider.GetRequiredService<LogTextFormatter>()));

    private static EventLogLoggerProvider CreateEventLogProvider() => new(new EventLogSettings
    {
        SourceName = EventSource,
        Filter = (_, level) => level >= LogLevel.Warning
    });
}

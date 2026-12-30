namespace CodeReviewer.Hosting;

/// <summary>Reads the settings before the real container exists, because the container needs them.</summary>
internal static class SettingsLoader
{
    /// <summary>Returns null after reporting why the file cannot be used. A missing file gives the defaults.</summary>
    public static async Task<ReviewerSettings?> TryLoadAsync(string dataDirectory)
    {
        AppPaths paths = new(dataDirectory);
        ServiceCollection services = new();
        services.AddFoundation(paths, new ReviewerSettings());
        services.AddCommandLogging(paths);
        await using ServiceProvider provider = services.BuildServiceProvider();
        try
        {
            return provider.GetRequiredService<ISettingsStore>().Load();
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // The logger is used instead of the console, so a service leaves a trace in its log file as well.
            ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger(HostLogging.Category);
            logger.LogError("{File} cannot be used. {Problem}", paths.SettingsFile, exception.Message);
            return null;
        }
    }
}

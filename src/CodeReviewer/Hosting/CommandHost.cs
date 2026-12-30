using CodeReviewer.Cli;

namespace CodeReviewer.Hosting;

/// <summary>Runs one console command with freshly loaded settings and its own services.</summary>
internal static class CommandHost
{
    public static async Task<int> RunAsync(CommandLine commandLine, CancellationToken cancellationToken)
    {
        ReviewerSettings? settings = await SettingsLoader.TryLoadAsync(commandLine.DataDirectory);
        if (settings is null)
        {
            if (!commandLine.WorksWithoutSettings)
            {
                return ExitCodes.Problem;
            }

            settings = new ReviewerSettings();
        }

        AppPaths paths = new(commandLine.DataDirectory, settings.WorkspaceRoot);
        await using ServiceProvider services = ReviewerServices.CreateForCommands(paths, settings);
        CommandRouter router = services.GetRequiredService<CommandRouter>();
        return await router.RunAsync(commandLine.Command, commandLine.Arguments, cancellationToken);
    }
}

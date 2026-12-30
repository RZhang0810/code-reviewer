namespace CodeReviewer.Cli;

/// <summary>Lists the commands. It resolves them when it runs, because it is one of them.</summary>
internal sealed class HelpCommand(IServiceProvider services, AppPaths paths) : ICliCommand
{
    private static readonly string[] Order = ["menu", "run", "doctor", "projects", "tunnel", "sessions", "service", "help"];

    public string Name => "help";

    public IReadOnlyList<string> Usage { get; } = ["help  Show this text."];

    public Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (arguments.Count > 0)
        {
            return Task.FromResult(CommandUsage.Reject(this));
        }

        IEnumerable<ICliCommand> commands = services
            .GetServices<ICliCommand>()
            .OrderBy(command => Array.IndexOf(Order, command.Name) is >= 0 and int position ? position : Order.Length);
        Console.WriteLine("Reviews GitLab merge requests when a comment mentions the project's bot.");
        Console.WriteLine();
        Console.WriteLine($"Usage: CodeReviewer [{CommandLine.DataDirectoryOption} <path>] <command>");
        Console.WriteLine();
        CommandUsage.Write(Console.Out, commands);
        Console.WriteLine();
        Console.WriteLine($"Data directory: {paths.DataDirectory}");
        Console.WriteLine($"Change it with {CommandLine.DataDirectoryOption} or the variable {AppPaths.DataDirectoryVariable}.");
        return Task.FromResult(ExitCodes.Ok);
    }
}

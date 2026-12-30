namespace CodeReviewer.Cli;

/// <summary>A console command, such as <c>sessions</c>. Hosted services are not running while one executes, except for <c>run</c>.</summary>
public interface ICliCommand
{
    string Name { get; }

    /// <summary>One line per supported form, shown by <c>help</c>.</summary>
    IReadOnlyList<string> Usage { get; }

    /// <summary>Runs with the arguments after the command name and returns the process exit code.</summary>
    Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

using CodeReviewer.Cli;
using CodeReviewer.Hosting;
using CodeReviewer.Terminal;

namespace CodeReviewer;

/// <summary>Reads the command line and runs one console command.</summary>
internal static class Program
{
    public static async Task<int> Main(string[] arguments)
    {
        InteractiveTerminal.Prepare();
        if (!CommandLine.TryParse(arguments, out CommandLine? commandLine, out string? problem))
        {
            Console.Error.WriteLine(problem);
            return ExitCodes.UsageError;
        }

        using ConsoleCancellation cancellation = new();
        return await CommandHost.RunAsync(commandLine, cancellation.Token);
    }
}

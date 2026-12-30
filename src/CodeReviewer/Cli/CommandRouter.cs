using CodeReviewer.Secrets;

namespace CodeReviewer.Cli;

/// <summary>Finds and runs one command and turns every failure into a short message and an exit code.</summary>
internal sealed class CommandRouter(IEnumerable<ICliCommand> commands, ISecretRedactor redactor)
{
    private const int MaxMessageLength = 600;

    public async Task<int> RunAsync(string name, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ICliCommand? command = commands.FirstOrDefault(
            candidate => candidate.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (command is null)
        {
            Console.Error.WriteLine($"Unknown command '{name}'. Run 'help' for the supported commands.");
            return ExitCodes.UsageError;
        }

        if (arguments.Count == 1 && CommandLine.IsHelpOption(arguments[0]))
        {
            CommandUsage.Write(Console.Out, [command]);
            return ExitCodes.Ok;
        }

        try
        {
            return await command.RunAsync(arguments, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Cancelled.");
            return ExitCodes.Problem;
        }
        catch (Exception exception)
        {
            string message = redactor.Summarize(exception.Message, MaxMessageLength);
            Console.Error.WriteLine($"'{command.Name}' failed: {message} ({exception.GetType().Name})");
            return ExitCodes.Problem;
        }
    }
}

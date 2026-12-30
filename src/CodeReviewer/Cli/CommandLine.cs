using System.Diagnostics.CodeAnalysis;

namespace CodeReviewer.Cli;

/// <summary>The data directory, the command and the arguments after it.</summary>
internal sealed record CommandLine(string DataDirectory, string Command, IReadOnlyList<string> Arguments)
{
    public const string DataDirectoryOption = "--data-dir";

    private const string HelpCommandName = "help";
    private const string ServiceCommandName = "service";
    private static readonly string[] HelpOptions = ["--help", "-h", "-?", "/?"];

    /// <summary>These only print text, so a broken settings file must not block them.</summary>
    public bool WorksWithoutSettings => Command is HelpCommandName or ServiceCommandName;

    public static bool IsHelpOption(string argument) => HelpOptions.Contains(argument, StringComparer.OrdinalIgnoreCase);

    /// <summary>Accepts <c>[--data-dir path] [command] [arguments]</c>. Without a command it selects help.</summary>
    public static bool TryParse(
        string[] arguments,
        [NotNullWhen(true)] out CommandLine? commandLine,
        [NotNullWhen(false)] out string? problem)
    {
        commandLine = null;
        if (!TryReadDataDirectory(arguments, out string? dataDirectory, out string[] rest))
        {
            problem = $"{DataDirectoryOption} needs a valid directory path.";
            return false;
        }

        string command = rest.Length == 0 || IsHelpOption(rest[0]) ? HelpCommandName : rest[0].ToLowerInvariant();
        if (command.StartsWith('-'))
        {
            problem = $"Unknown option '{rest[0]}'. Run '{HelpCommandName}' for the supported commands.";
            return false;
        }

        problem = null;
        commandLine = new CommandLine(dataDirectory, command, rest.Length == 0 ? [] : rest[1..]);
        return true;
    }

    private static bool TryReadDataDirectory(
        string[] arguments,
        [NotNullWhen(true)] out string? dataDirectory,
        out string[] rest)
    {
        dataDirectory = null;
        rest = arguments;
        string? value = null;
        if (arguments.Length > 0 && arguments[0].StartsWith($"{DataDirectoryOption}=", StringComparison.Ordinal))
        {
            value = arguments[0][(DataDirectoryOption.Length + 1)..];
            rest = arguments[1..];
        }
        else if (arguments.Length > 0 && arguments[0] == DataDirectoryOption)
        {
            value = arguments.Length > 1 ? arguments[1] : string.Empty;
            rest = arguments.Length > 1 ? arguments[2..] : [];
        }

        try
        {
            dataDirectory = value is null
                ? AppPaths.ResolveDataDirectory()
                : Path.GetFullPath(Environment.ExpandEnvironmentVariables(value));
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or IOException)
        {
            return false;
        }
    }
}

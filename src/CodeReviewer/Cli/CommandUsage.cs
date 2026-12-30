namespace CodeReviewer.Cli;

/// <summary>Prints the supported forms of commands with aligned descriptions.</summary>
internal static class CommandUsage
{
    private const string DescriptionSeparator = "  ";

    public static void Write(TextWriter output, IEnumerable<ICliCommand> commands)
    {
        List<(string Form, string Description)> lines = commands
            .SelectMany(command => command.Usage)
            .Select(Split)
            .ToList();
        int width = lines.Max(line => line.Form.Length);
        foreach ((string form, string description) in lines)
        {
            output.WriteLine($"  {form.PadRight(width)}   {description}".TrimEnd());
        }
    }

    /// <summary>Reports wrong arguments and returns the exit code for them.</summary>
    public static int Reject(ICliCommand command)
    {
        Console.Error.WriteLine($"These arguments are not valid. Supported forms of '{command.Name}':");
        Write(Console.Error, [command]);
        return ExitCodes.UsageError;
    }

    /// <summary>Commands separate the form from its description with at least two spaces.</summary>
    private static (string Form, string Description) Split(string line)
    {
        int end = line.IndexOf(DescriptionSeparator, StringComparison.Ordinal);
        return end < 0 ? (line, string.Empty) : (line[..end], line[end..].Trim());
    }
}

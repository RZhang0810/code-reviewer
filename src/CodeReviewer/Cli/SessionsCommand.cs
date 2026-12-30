using System.Globalization;
using CodeReviewer.Models;
using CodeReviewer.Persistence;
using CodeReviewer.Terminal;
using Spectre.Console;

namespace CodeReviewer.Cli;

/// <summary>Lists the native agent sessions of one merge request with the commands that open them.</summary>
internal sealed class SessionsCommand(
    IDatabase database,
    ISessionStore sessions,
    IAgentInspector inspector,
    ReviewerSettings settings) : ICliCommand
{
    private const int Success = 0;
    private const int InvalidArguments = 2;
    private const int LabelWidth = 13;
    private const string MissingDirectory =
        "This directory no longer exists. Create it again before you run the commands below.";

    public string Name => "sessions";

    public IReadOnlyList<string> Usage { get; } =
    [
        "sessions <alias> <mr-iid>",
        "sessions <instance> <project-id> <mr-iid>"
    ];

    public async Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (!TryReadMergeRequest(arguments, out MergeRequestKey mergeRequest, out string? problem))
        {
            Console.Error.WriteLine(problem);
            foreach (string form in Usage)
            {
                Console.Error.WriteLine($"  {form}");
            }

            return InvalidArguments;
        }

        await database.InitializeAsync(cancellationToken);
        IReadOnlyList<AgentSession> found = await sessions.ListAsync(mergeRequest, cancellationToken);
        Console.WriteLine(found.Count == 0
            ? $"No agent sessions are saved for {mergeRequest}."
            : $"Agent sessions for {mergeRequest}:");
        foreach (AgentSession session in found.OrderByDescending(session => session.IsActive))
        {
            Write(session);
        }

        return Success;
    }

    private bool TryReadMergeRequest(
        IReadOnlyList<string> arguments,
        out MergeRequestKey mergeRequest,
        out string? problem)
    {
        mergeRequest = default;
        problem = "Expected a project and a merge request number:";
        if (arguments.Count is not (2 or 3) || !TryReadNumber(arguments[^1], out long iid))
        {
            return false;
        }

        ProjectKey? project = arguments.Count == 2
            ? FindProject(arguments[0], out problem)
            : ReadProject(arguments[0], arguments[1]);
        if (project is not { } key)
        {
            return false;
        }

        mergeRequest = new MergeRequestKey(key.InstanceKey, key.ProjectId, iid);
        problem = null;
        return true;
    }

    /// <summary>
    /// Uses the settings instead of the project registry, because the sessions of a disabled or incomplete project stay
    /// available.
    /// </summary>
    private ProjectKey? FindProject(string alias, out string? problem)
    {
        List<ProjectKey> matches = settings.Projects
            .Where(project => project.Alias.Equals(alias, StringComparison.OrdinalIgnoreCase))
            .Select(project => new ProjectKey(project.Instance, project.ProjectId))
            .Distinct()
            .ToList();
        problem = matches.Count == 0
            ? $"No configured project has the alias '{alias}'. Use the instance and project ID instead:"
            : $"More than one project has the alias '{alias}'. Use the instance and project ID instead:";
        return matches.Count == 1 ? matches[0] : null;
    }

    /// <summary>The project can be missing from the settings. Its saved sessions are still listed.</summary>
    private static ProjectKey? ReadProject(string instance, string projectId) =>
        TryReadNumber(projectId, out long id) ? new ProjectKey(instance, id) : null;

    private static bool TryReadNumber(string text, out long number) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0;

    private void Write(AgentSession session)
    {
        string agent = settings.Models.Agents.TryGetValue(session.Key.AgentKey, out AgentSettings? configured)
            ? $"{configured.DisplayName} ({session.Key.AgentKey})"
            : session.Key.AgentKey;
        Console.WriteLine();
        if (InteractiveTerminal.IsAvailable)
        {
            WriteStyled(session, agent);
            return;
        }

        Console.WriteLine($"{agent}, {session.Key.Role.ToString().ToLowerInvariant()}, {DescribeState(session)}");
        Console.WriteLine($"  Created:   {FormatTime(session.CreatedAt)}");
        Console.WriteLine($"  Directory: {session.WorkingDirectory}");
        if (!Directory.Exists(session.WorkingDirectory))
        {
            Console.WriteLine($"  {MissingDirectory}");
        }

        Console.WriteLine("  Resume:");
        Console.WriteLine(inspector.GetResumeCommand(session));
    }

    /// <summary>The command stays free of borders and added line breaks, so it can be copied.</summary>
    private void WriteStyled(AgentSession session, string agent)
    {
        (string symbol, Color color) = session.IsActive ? (Symbols.Active, Palette.Good) : (Symbols.Waiting, Palette.Muted);
        WriteLine(
            ($"{symbol} ", color),
            (agent, Palette.Strong),
            ($"  {session.Key.Role.ToString().ToLowerInvariant()}  {Symbols.Dot}  ", Palette.Muted),
            (DescribeState(session), color));
        WriteLine(("  Created".PadRight(LabelWidth), Palette.Muted), (FormatTime(session.CreatedAt), null));

        // Written directly, because a styled line is cut when it is longer than the window.
        AnsiConsole.Write(Widgets.Muted("  Directory".PadRight(LabelWidth)));
        Console.WriteLine(session.WorkingDirectory);
        if (!Directory.Exists(session.WorkingDirectory))
        {
            WriteLine(($"  {Symbols.Caution} {MissingDirectory}", Palette.Caution));
        }

        WriteLine(("  Resume", Palette.Muted));
        Console.WriteLine(inspector.GetResumeCommand(session));
    }

    private static void WriteLine(params (string Text, Style? Style)[] parts)
    {
        AnsiConsole.Write(Widgets.Parts(parts));
        Console.WriteLine();
    }

    private static string DescribeState(AgentSession session)
    {
        if (session.RetiredAt is not { } retiredAt)
        {
            return "active";
        }

        string reason = session.RetiredByNoteId is { } note ? $" by the fresh request in note {note}" : string.Empty;
        return $"retired {FormatTime(retiredAt)}{reason}";
    }

    private static string FormatTime(DateTimeOffset time) =>
        time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
}

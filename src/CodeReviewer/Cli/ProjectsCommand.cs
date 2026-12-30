using System.Globalization;
using CodeReviewer.Secrets;

namespace CodeReviewer.Cli;

/// <summary>Shows and changes the configured projects. It never prints a token.</summary>
internal sealed class ProjectsCommand(
    ISettingsStore settingsStore,
    ISecretStore secrets,
    IConsolePrompt prompt,
    ProjectSetup setup) : ICliCommand
{
    public const string RestartNotice = "A running reviewer uses the change after a restart.";

    private static readonly string[] Headers =
        ["ALIAS", "INSTANCE", "ID", "ENABLED", "CI", "ACCESS TOKEN", "WEBHOOK TOKEN", "WEBHOOK PATH"];

    public string Name => "projects";

    public IReadOnlyList<string> Usage { get; } =
    [
        "projects [list]             Show the configured projects.",
        "projects add <alias>        Add a project. Tokens are read from hidden prompts.",
        "projects configure <alias>  Enter the tokens of a project again.",
        "projects enable <alias>     Use the project again.",
        "projects disable <alias>    Ignore the project and keep its settings.",
        "projects remove <alias>     Delete the project's settings and stored tokens."
    ];

    public Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        string action = arguments.Count == 0 ? "list" : arguments[0].ToLowerInvariant();
        return (action, arguments.Count) switch
        {
            ("list", <= 1) => Task.FromResult(List()),
            ("add", 2) => setup.AddAsync(arguments[1], cancellationToken),
            ("configure", 2) => setup.ConfigureAsync(arguments[1], cancellationToken),
            ("enable", 2) => Task.FromResult(SetEnabled(arguments[1], enabled: true)),
            ("disable", 2) => Task.FromResult(SetEnabled(arguments[1], enabled: false)),
            ("remove", 2) => Task.FromResult(Remove(arguments[1], cancellationToken)),
            _ => Task.FromResult(CommandUsage.Reject(this))
        };
    }

    private int List()
    {
        ReviewerSettings settings = settingsStore.Load();
        if (settings.Projects.Count == 0)
        {
            Console.WriteLine("No project is configured. Run 'projects add <alias>'.");
            return ExitCodes.Ok;
        }

        TextTable.Write(Console.Out, Headers, settings.Projects.Select(project => CreateRow(settings, project)).ToList());
        WriteProblems(settingsStore.Validate(settings).Where(problem => problem.Project is not null));
        return ExitCodes.Ok;
    }

    private IReadOnlyList<string> CreateRow(ReviewerSettings settings, ProjectSettings project) =>
    [
        project.Alias,
        project.Instance,
        project.ProjectId.ToString(CultureInfo.InvariantCulture),
        project.Enabled ? "yes" : "no",
        (project.Ci ?? settings.ProjectDefaults.Ci) == CiPolicy.Required ? "required" : "not required",
        DescribeSecret(project.AccessTokenRef),
        DescribeSecret(project.SigningTokenRef),
        WebhookAddress.GetPath(settings, project)
    ];

    private string DescribeSecret(string reference) => secrets.Exists(reference) ? "stored" : "missing";

    private int SetEnabled(string alias, bool enabled)
    {
        ReviewerSettings settings = settingsStore.Load();
        if (ProjectLookup.Find(settings, alias) is not { } project)
        {
            return ExitCodes.Problem;
        }

        project.Enabled = enabled;
        settingsStore.Save(settings);
        Console.WriteLine($"Project '{project.Alias}' is {(enabled ? "enabled" : "disabled")}. {RestartNotice}");
        return enabled ? ReportReadiness(settings, project) : ExitCodes.Ok;
    }

    private int ReportReadiness(ReviewerSettings settings, ProjectSettings project)
    {
        ProjectKey key = new(project.Instance, project.ProjectId);
        List<SettingsProblem> problems = settingsStore.Validate(settings)
            .Where(problem => problem.Project == key)
            .ToList();
        WriteProblems(problems);
        bool hasTokens = secrets.Exists(project.AccessTokenRef) && secrets.Exists(project.SigningTokenRef);
        if (!hasTokens)
        {
            Console.WriteLine($"A token is missing. Run 'projects configure {project.Alias}'.");
        }

        return hasTokens && problems.Count == 0 ? ExitCodes.Ok : ExitCodes.Problem;
    }

    private int Remove(string alias, CancellationToken cancellationToken)
    {
        ReviewerSettings settings = settingsStore.Load();
        if (ProjectLookup.Find(settings, alias) is not { } project)
        {
            return ExitCodes.Problem;
        }

        if (!prompt.Confirm($"Delete the settings and stored tokens of project '{project.Alias}'?", defaultValue: false))
        {
            Console.WriteLine("Nothing was changed.");
            return ExitCodes.Ok;
        }

        cancellationToken.ThrowIfCancellationRequested();
        settings.Projects.Remove(project);
        settingsStore.Save(settings);
        DeleteUnusedSecrets(settings, project);
        Console.WriteLine($"Project '{project.Alias}' was removed. {RestartNotice}");
        Console.WriteLine("Its history, checkouts and agent sessions stay on this computer. GitLab was not changed.");
        return ExitCodes.Ok;
    }

    private void DeleteUnusedSecrets(ReviewerSettings settings, ProjectSettings removed)
    {
        IEnumerable<string> stillUsed = settings.Projects
            .SelectMany(project => new[] { project.AccessTokenRef, project.SigningTokenRef })
            .Append(settings.Tunnel.AuthtokenRef);
        string[] unused = new[] { removed.AccessTokenRef, removed.SigningTokenRef }
            .Except(stillUsed, StringComparer.OrdinalIgnoreCase)
            .Where(secrets.Exists)
            .ToArray();
        foreach (string reference in unused)
        {
            secrets.Delete(reference);
        }
    }

    private static void WriteProblems(IEnumerable<SettingsProblem> problems)
    {
        foreach (SettingsProblem problem in problems)
        {
            Console.WriteLine($"{problem.Setting}: {problem.Message}");
        }
    }
}

using System.Globalization;
using CodeReviewer.Cli;
using CodeReviewer.Hosting;
using CodeReviewer.Terminal;
using Spectre.Console;

namespace CodeReviewer.Menu;

/// <summary>The interactive menu. Every choice runs the same command that can also be typed.</summary>
internal sealed class MenuCommand(SetupOverviewReader reader, IConsolePrompt prompt, AppPaths paths) : ICliCommand
{
    private static readonly IReadOnlyList<MenuItem<MenuAction>> HomeItems =
    [
        new('1', "Start reviewing", "Open the webhook and tunnel, and show live progress", MenuAction.Start),
        new('2', "Projects", "Add a project, replace its tokens, turn it on or off", MenuAction.Projects),
        new('3', "Tunnel", "Set the ngrok domain and authtoken", MenuAction.Tunnel),
        new('4', "Check setup", "Look for missing tools, sign-ins, tokens and access", MenuAction.CheckSetup),
        new('5', "Agent sessions", "Find the conversations behind a merge request", MenuAction.Sessions),
        new('6', "Bot commands", "What you can write in a merge request", MenuAction.BotCommands),
        new('0', "Exit", string.Empty, MenuAction.Back)
    ];

    private static readonly IReadOnlyList<MenuItem<MenuAction>> ProjectItems =
    [
        new('1', "Add a project", "Enter its GitLab ID and tokens", MenuAction.AddProject),
        new('2', "Replace tokens", "Enter the access token or signing token again", MenuAction.ReplaceTokens),
        new('3', "Turn on or off", "Keep the settings but ignore its webhooks", MenuAction.ToggleProject),
        new('4', "Remove a project", "Delete its settings and stored tokens", MenuAction.RemoveProject),
        new('0', "Back", string.Empty, MenuAction.Back)
    ];

    public string Name => "menu";

    public IReadOnlyList<string> Usage { get; } = ["menu  Open the interactive menu."];

    public async Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (arguments.Count > 0)
        {
            return CommandUsage.Reject(this);
        }

        if (!InteractiveTerminal.IsAvailable)
        {
            Console.Error.WriteLine("The menu needs an interactive console. Run 'help' for the other commands.");
            return ExitCodes.Problem;
        }

        try
        {
            await ShowHomeAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Ctrl+C is a normal way to leave the menu.
        }

        AnsiConsole.Clear();
        return ExitCodes.Ok;
    }

    private async Task ShowHomeAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            SetupOverview overview = reader.Read();
            MenuView.ShowHome(overview);
            int suggested = IndexOf(HomeItems, overview.NextStep);
            MenuAction action = MenuPicker.Choose(HomeItems, suggested, cancellationToken)?.Value ?? MenuAction.Back;
            if (action == MenuAction.Back)
            {
                return;
            }

            await HandleAsync(action, overview, cancellationToken);
        }
    }

    private async Task HandleAsync(MenuAction action, SetupOverview overview, CancellationToken cancellationToken)
    {
        switch (action)
        {
            case MenuAction.Start:
                await StartAsync(cancellationToken);
                break;
            case MenuAction.Projects:
                await ShowProjectsAsync(cancellationToken);
                break;
            case MenuAction.Tunnel:
                await RunAndPauseAsync("Tunnel", "The authtoken stays hidden while you type", cancellationToken, "tunnel", "configure");
                break;
            case MenuAction.CheckSetup:
                await RunAndPauseAsync("Check setup", "This reads from GitLab but runs no model", cancellationToken, "doctor");
                break;
            case MenuAction.Sessions:
                await ShowSessionsAsync(overview, cancellationToken);
                break;
            case MenuAction.BotCommands:
                MenuView.ShowBotCommands();
                Pause(cancellationToken);
                break;
        }
    }

    /// <summary>A normal stop returns to the menu at once. A problem stays on the screen until a key is pressed.</summary>
    private async Task StartAsync(CancellationToken cancellationToken)
    {
        MenuView.ShowTitle("Start reviewing", "Starting the webhook, the workers and the tunnel");
        if (await RunAsync(cancellationToken, "run") != ExitCodes.Ok)
        {
            Pause(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private async Task ShowProjectsAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            SetupOverview overview = reader.Read();
            MenuView.ShowProjects(overview);
            MenuAction action = MenuPicker.Choose(ProjectItems, 0, cancellationToken)?.Value ?? MenuAction.Back;
            switch (action)
            {
                case MenuAction.Back:
                    return;
                case MenuAction.AddProject:
                    await AddProjectAsync(cancellationToken);
                    break;
                default:
                    await ChangeProjectAsync(action, overview, cancellationToken);
                    break;
            }
        }
    }

    private async Task AddProjectAsync(CancellationToken cancellationToken)
    {
        MenuView.ShowTitle("Add a project", "Tokens stay hidden while you type");
        string alias = prompt.ReadLine("Short name, for example billing-api (empty goes back)");
        if (alias.Length > 0)
        {
            await RunAsync(cancellationToken, "projects", "add", alias);
            Pause(cancellationToken);
        }
    }

    private async Task ChangeProjectAsync(MenuAction action, SetupOverview overview, CancellationToken cancellationToken)
    {
        if (ChooseProject(overview, cancellationToken) is not { } project)
        {
            return;
        }

        (string title, string command) = action switch
        {
            MenuAction.ReplaceTokens => ("Replace tokens", "configure"),
            MenuAction.RemoveProject => ("Remove a project", "remove"),
            _ => project.Enabled ? ("Turn off", "disable") : ("Turn on", "enable")
        };
        await RunAndPauseAsync(title, project.Alias, cancellationToken, "projects", command, project.Alias);
    }

    private async Task ShowSessionsAsync(SetupOverview overview, CancellationToken cancellationToken)
    {
        if (ChooseProject(overview, cancellationToken) is not { } project)
        {
            return;
        }

        MenuView.ShowTitle("Agent sessions", project.Alias);
        string number = prompt.ReadLine("Merge request number (empty goes back)").TrimStart('!');
        if (number.Length > 0)
        {
            Console.WriteLine();
            await RunAsync(cancellationToken, "sessions", project.Alias, number);
            Pause(cancellationToken);
        }
    }

    private static ProjectSummary? ChooseProject(SetupOverview overview, CancellationToken cancellationToken)
    {
        if (overview.Projects.Count == 0)
        {
            MenuView.ShowTitle("Projects", "Add a project first");
            Pause(cancellationToken);
            return null;
        }

        if (overview.Projects.Count == 1)
        {
            return overview.Projects[0];
        }

        MenuView.ShowTitle("Choose a project", null);
        List<MenuItem<ProjectSummary>> items = [.. overview.Projects.Select((project, index) => new MenuItem<ProjectSummary>(
            GetKey(index),
            project.Alias,
            $"ID {project.ProjectId.ToString(CultureInfo.InvariantCulture)}",
            project))];
        return MenuPicker.Choose(items, 0, cancellationToken)?.Value;
    }

    /// <summary>1 to 9, then letters. Further projects are still reachable with the arrow keys.</summary>
    private static char GetKey(int index) => index switch
    {
        < 9 => (char)('1' + index),
        < 35 => (char)('A' + index - 9),
        _ => ' '
    };

    private async Task RunAndPauseAsync(string title, string? note, CancellationToken cancellationToken, params string[] command)
    {
        MenuView.ShowTitle(title, note);
        await RunAsync(cancellationToken, command);
        Pause(cancellationToken);
    }

    private Task<int> RunAsync(CancellationToken cancellationToken, params string[] command) =>
        CommandHost.RunAsync(new CommandLine(paths.DataDirectory, command[0], command[1..]), cancellationToken);

    private static void Pause(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AnsiConsole.WriteLine();
        AnsiConsole.Write(Widgets.Muted("  Press any key to go back"));
        ConsoleKeys.DiscardPending();
        ConsoleKeys.Wait(cancellationToken);
    }

    private static int IndexOf(IReadOnlyList<MenuItem<MenuAction>> items, MenuAction action)
    {
        for (int index = 0; index < items.Count; index++)
        {
            if (items[index].Value == action)
            {
                return index;
            }
        }

        return 0;
    }
}

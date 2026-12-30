using System.Globalization;
using CodeReviewer.Terminal;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace CodeReviewer.Menu;

/// <summary>Draws the parts of the menu above the choices.</summary>
internal static class MenuView
{
    private const int LabelWidth = 11;

    /// <summary>Lines of the home screen without the project rows: heading, boxes, choices and the hint below them.</summary>
    private const int HomeLines = 22;
    private const int MinHomeProjects = 3;

    private static readonly (string Command, string Meaning)[] BotCommands =
    [
        ("@bot", "General review of the whole merge request"),
        ("@bot in-depth", "Deeper review with higher effort"),
        ("@bot focus <area>", "Review paths, a component or a behavior"),
        ("@bot incremental", "Review what changed since the last complete review"),
        ("@bot recheck", "Check whether earlier findings are fixed"),
        ("@bot fresh", "Start new agent conversations, then review"),
        ("@bot <question>", "Answer in the same discussion"),
        ("@bot status", "Show the progress"),
        ("@bot cancel", "Stop the active review")
    ];

    public static void ShowHome(SetupOverview overview)
    {
        AnsiConsole.Clear();
        Write(
            Text.Empty,
            RenderBanner(overview),
            Widgets.Muted("  Reviews GitLab merge requests when you mention a project's bot"),
            Text.Empty,
            Widgets.Box("Setup", null, RenderSetup(overview)),
            RenderHomeProjects(overview.Projects),
            Text.Empty);
    }

    /// <summary>The choices below must stay visible, so a long list is cut here. The projects screen shows all.</summary>
    private static Panel RenderHomeProjects(IReadOnlyList<ProjectSummary> projects)
    {
        int visible = Math.Max(MinHomeProjects, Console.WindowHeight - HomeLines);
        string? note = projects.Count > visible ? $"{visible} of {projects.Count}" : null;
        return Widgets.Box("Projects", note, RenderProjects([.. projects.Take(visible)]));
    }

    public static void ShowProjects(SetupOverview overview)
    {
        ShowTitle("Projects", "A running reviewer uses changes after a restart");
        Write(Widgets.Box("Configured", null, RenderProjects(overview.Projects)), Text.Empty);
    }

    public static void ShowBotCommands()
    {
        ShowTitle("Bot commands", "Write these in a merge request comment. Use the bot's real name instead of @bot");
        Grid grid = CreateFields(22);
        foreach ((string command, string meaning) in BotCommands)
        {
            grid.AddRow(Widgets.Line(command, Palette.Title), Widgets.Line(meaning));
        }

        Write(
            Widgets.Box("Commands", null, grid),
            Widgets.Muted("  Depth and scope can be combined, for example: @bot in-depth focus src/Api"));
    }

    public static void ShowTitle(string title, string? note)
    {
        AnsiConsole.Clear();
        Write(
            Text.Empty,
            Widgets.Parts(("  CODE REVIEWER", Palette.Muted), ($"  {Symbols.Dot}  ", Palette.Line), (title, Palette.Strong)),
            Widgets.Muted($"  {note}"),
            Text.Empty);
    }

    private static IRenderable RenderBanner(SetupOverview overview)
    {
        if (overview.IsRunning)
        {
            return Widgets.Banner(Symbols.Active, Palette.Good, "Already running", "in another window or as a service");
        }

        return overview.CanStart
            ? Widgets.Banner(Symbols.Active, Palette.Accent, "Ready to start", null)
            : Widgets.Banner(Symbols.Caution, Palette.Caution, "Setup needed", null);
    }

    private static Grid RenderSetup(SetupOverview overview)
    {
        Grid grid = CreateFields(LabelWidth);
        grid.AddRow(Widgets.Muted("Webhook"), Widgets.Line(overview.WebhookUrl ?? "appears after the tunnel setup"));
        grid.AddRow(Widgets.Muted("Tunnel"), RenderTunnel(overview));
        grid.AddRow(
            Widgets.Muted("Limits"),
            Widgets.Line($"{overview.ConcurrentReviews} reviews and {overview.ConcurrentModels} model processes at once"));
        return grid;
    }

    private static StyledLine RenderTunnel(SetupOverview overview)
    {
        if (!overview.TunnelEnabled)
        {
            return Widgets.Parts(("turned off in the settings", Palette.Muted));
        }

        return (overview.HasTunnelDomain, overview.HasAuthtoken) switch
        {
            (true, true) => Widgets.Parts(($"{Symbols.Done} ", Palette.Good), ("domain and authtoken stored", null)),
            (true, false) => Widgets.Parts(($"{Symbols.Caution} authtoken missing", Palette.Caution)),
            _ => Widgets.Parts(($"{Symbols.Caution} domain missing", Palette.Caution))
        };
    }

    private static IRenderable RenderProjects(IReadOnlyList<ProjectSummary> projects)
    {
        if (projects.Count == 0)
        {
            return Widgets.Line($"{Symbols.Caution} No project yet. Add one to start.", Palette.Caution);
        }

        Grid grid = new() { Expand = true };
        grid.AddColumn(Widgets.Column(rightPadding: 4));
        grid.AddColumn(Widgets.Column(rightPadding: 4));
        grid.AddColumn(Widgets.Column());
        foreach (ProjectSummary project in projects)
        {
            (string text, Color color) = DescribeState(project);
            grid.AddRow(
                Widgets.Line(project.Alias, Palette.Project),
                Widgets.Muted($"ID {project.ProjectId.ToString(CultureInfo.InvariantCulture)}"),
                Widgets.Line(text, color));
        }

        return grid;
    }

    private static (string Text, Color Color) DescribeState(ProjectSummary project) => project switch
    {
        { Enabled: false } => ($"{Symbols.Waiting} off", Palette.Muted),
        { Problem: { } problem } => ($"{Symbols.Caution} {problem}", Palette.Caution),
        _ => ($"{Symbols.Done} ready", Palette.Good)
    };

    private static Grid CreateFields(int labelWidth)
    {
        Grid grid = new() { Expand = true };
        grid.AddColumn(Widgets.Column(labelWidth, rightPadding: 2));
        grid.AddColumn(Widgets.Column());
        return grid;
    }

    private static void Write(params IRenderable[] parts) => AnsiConsole.Write(new Rows(parts));
}

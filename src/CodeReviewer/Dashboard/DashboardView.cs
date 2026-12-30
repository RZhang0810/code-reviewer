using System.Globalization;
using CodeReviewer.Persistence;
using CodeReviewer.Terminal;
using CodeReviewer.Tunnel;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace CodeReviewer.Dashboard;

/// <summary>Draws the overview: totals, active reviews, the last ended reviews and what happened lately.</summary>
internal static class DashboardView
{
    public static IRenderable Render(DashboardSnapshot snapshot, int height, DashboardMode mode)
    {
        DashboardLayout layout = DashboardLayout.Create(snapshot, height);
        List<IRenderable> parts = [Text.Empty, RenderBanner(snapshot, mode), RenderTotals(snapshot)];
        if (snapshot.IsIdle)
        {
            parts.Add(Widgets.Muted($"  {snapshot.WebhookUrl ?? "no public address"}"));
        }

        parts.Add(Text.Empty);
        parts.Add(Widgets.Box("Reviews", null, RenderReviews(snapshot, layout)));
        if (layout.Projects > 0)
        {
            string? note = layout.Projects < snapshot.Projects.Count ? $"{layout.Projects} of {snapshot.Projects.Count}" : null;
            parts.Add(Widgets.Box("Projects", note, RenderProjects(snapshot.Projects.Take(layout.Projects))));
        }

        if (layout.Recent > 0)
        {
            parts.Add(Widgets.Box("Recently completed", null, RenderRecent(snapshot, layout.Recent)));
        }

        parts.Add(Widgets.Box("Activity", null, RenderEvents(snapshot, layout.Events)));
        parts.Add(Text.Empty);
        parts.Add(RenderKeys(mode));
        return new Rows(parts);
    }

    /// <summary>A few words for the title of the window, which stays visible in the taskbar.</summary>
    public static string DescribeState(DashboardSnapshot snapshot)
    {
        int running = snapshot.Reviews.Count(review => review.IsRunning);
        int queued = snapshot.Reviews.Count - running;
        return (running, queued) switch
        {
            (0, 0) => IsReachable(snapshot.Tunnel) ? "waiting" : "tunnel offline",
            (_, 0) => $"{running} running",
            _ => $"{running} running, {queued} queued"
        };
    }

    private static bool IsReachable(TunnelStatus tunnel) =>
        tunnel is TunnelStatus.Online or TunnelStatus.Starting or TunnelStatus.Disabled;

    private static IRenderable RenderBanner(DashboardSnapshot snapshot, DashboardMode mode)
    {
        (string symbol, Color color, string state) = mode == DashboardMode.Stopping
            ? (Symbols.Working, Palette.Caution, "Stopping, reviews go back to the queue")
            : snapshot.Tunnel switch
            {
                TunnelStatus.Online => (Symbols.Active, Palette.Good, "Online"),
                TunnelStatus.Starting => (Symbols.Working, Palette.Accent, "Connecting"),
                TunnelStatus.Disabled => (Symbols.Active, Palette.Good, "Listening"),
                TunnelStatus.ExternalTunnelRunning => (Symbols.Caution, Palette.Caution, "Another tunnel is running"),
                _ => (Symbols.Failed, Palette.Bad, "Tunnel offline")
            };
        int ready = snapshot.Projects.Count(project => project.IsReady);
        bool allReady = ready == snapshot.Projects.Count;
        string separator = $"  {Symbols.Dot}  ";
        return Widgets.Banner(
            ($"{symbol} ", color),
            (state, Palette.Strong),
            (separator, Palette.Line),
            ($"{(allReady ? string.Empty : $"{Symbols.Caution} ")}{ready}/{snapshot.Projects.Count} projects ready",
                allReady ? Palette.Muted : Palette.Caution),
            (separator, Palette.Line),
            ($"up {Widgets.Duration(snapshot.Uptime)} ", Palette.Muted));
    }

    private static StyledLine RenderTotals(DashboardSnapshot snapshot)
    {
        int running = snapshot.Reviews.Count(review => review.IsRunning);
        ReviewTotals session = snapshot.Session;
        string divider = $"   {Symbols.Divider}   ";
        return Widgets.Parts(
        [
            ("  ", null),
            .. RenderTotal(running, "running", Palette.Accent),
            ("   ", null),
            .. RenderTotal(snapshot.Reviews.Count - running, "queued", Palette.Queued),
            (divider, Palette.Line),
            ("since start  ", Palette.Muted),
            .. RenderTotal(session.Reviews, session.Reviews == 1 ? "review" : "reviews", Palette.Good),
            ("   ", null),
            .. RenderTotal(session.Findings, session.Findings == 1 ? "finding" : "findings", Palette.Project),
            ("   ", null),
            .. RenderTotal(session.Failed, "failed", Palette.Bad),
            (divider, Palette.Line),
            (snapshot.LastWebhook is { } age ? $"last webhook {Widgets.Ago(age)}" : "no webhook yet", Palette.Muted)
        ]);
    }

    /// <summary>Only numbers above zero stand out.</summary>
    private static (string Text, Style? Style)[] RenderTotal(int value, string noun, Color color) =>
    [
        (value.ToString(CultureInfo.InvariantCulture), value == 0 ? Palette.Muted : new Style(color, decoration: Decoration.Bold)),
        ($" {noun}", Palette.Muted)
    ];

    private static IRenderable RenderReviews(DashboardSnapshot snapshot, DashboardLayout layout)
    {
        if (snapshot.IsIdle)
        {
            return Widgets.Muted($"{Symbols.Waiting} Waiting. Mention a project's bot in a merge request to start a review.");
        }

        List<IRenderable> lines = [];
        ReviewCard[] visible = [.. snapshot.Reviews.Take(layout.Reviews)];
        int labelWidth = GetLabelWidth(visible
            .Where(review => !layout.Expanded.Contains(review.JobId))
            .Select(review => (review.Project, review.Iid)));
        for (int index = 0; index < visible.Length; index++)
        {
            ReviewCard review = visible[index];
            if (!layout.Expanded.Contains(review.JobId))
            {
                lines.Add(ReviewPanel.RenderLine(review, labelWidth));
                continue;
            }

            lines.AddRange(ReviewPanel.RenderSteps(review));
            if (index < visible.Length - 1)
            {
                lines.Add(Text.Empty);
            }
        }

        if (layout.Reviews < snapshot.Reviews.Count)
        {
            lines.Add(Widgets.Muted($"and {snapshot.Reviews.Count - layout.Reviews} more"));
        }

        lines.AddRange(snapshot.Commands.Take(layout.Commands).Select(RenderCommand));
        return new Rows(lines);
    }

    private static IRenderable RenderCommand(CommandLineItem command) => Widgets.Spread(
        Widgets.Parts(
        [
            ($"{ReviewPanel.GetSymbol(command.Agent.State)} ", ReviewPanel.GetColor(command.Agent.State)),
            .. Widgets.MergeRequest(command.Project, command.Iid),
            ($"  {command.Agent.Name} is {command.Agent.Status}", Palette.Muted)
        ]),
        Widgets.Muted(command.Agent.Elapsed is { } elapsed ? Widgets.Duration(elapsed) : string.Empty),
        ReviewPanel.TimeWidth);

    private static Grid RenderProjects(IEnumerable<ProjectLine> projects)
    {
        Grid grid = new() { Expand = true };
        grid.AddColumn(Widgets.Column(rightPadding: 3));
        grid.AddColumn(Widgets.Column(6, rightPadding: 3, alignment: Justify.Right));
        grid.AddColumn(Widgets.Column(rightPadding: 3));
        grid.AddColumn(Widgets.Column(7, rightPadding: 3, alignment: Justify.Right));
        grid.AddColumn(Widgets.Column(11, alignment: Justify.Right));
        grid.AddRow(
            Widgets.Muted("Project"),
            Widgets.Muted("ID"),
            Widgets.Muted("Status"),
            Widgets.Muted("Reviews"),
            Widgets.Muted("Last review"));
        foreach (ProjectLine project in projects)
        {
            grid.AddRow(
                Widgets.Line(project.Alias, Palette.Project),
                Widgets.Muted(project.ProjectId.ToString(CultureInfo.InvariantCulture)),
                project.IsReady
                    ? Widgets.Line($"{Symbols.Active} ready", Palette.Good)
                    : Widgets.Line($"{Symbols.Caution} {project.Problem}", Palette.Caution),
                Widgets.Line(project.Reviews.ToString(CultureInfo.InvariantCulture)),
                Widgets.Muted(project.LastReview is { } age ? Widgets.Ago(age) : "never"));
        }

        return grid;
    }

    private static Grid RenderRecent(DashboardSnapshot snapshot, int count)
    {
        Grid grid = new() { Expand = true };
        grid.AddColumn(Widgets.Column(6, rightPadding: 2));
        grid.AddColumn(Widgets.Column(rightPadding: 2));
        grid.AddColumn(Widgets.Column(rightPadding: 2));
        grid.AddColumn(Widgets.Column(rightPadding: 2));
        grid.AddColumn(Widgets.Column(ReviewPanel.TimeWidth, alignment: Justify.Right));
        foreach (FinishedReview review in snapshot.Recent.Take(count))
        {
            (string symbol, Color color) = GetResultStyle(review.State);
            string format = review.Time.Date == snapshot.Time.Date ? "HH:mm" : "MMM d";
            grid.AddRow(
                Widgets.Muted(review.Time.ToString(format, CultureInfo.InvariantCulture)),
                Widgets.Parts(Widgets.MergeRequest(review.Project, review.Iid)),
                Widgets.Line($"{symbol} {review.Result}", color),
                Widgets.Muted(review.Description),
                Widgets.Muted(Widgets.Duration(review.Duration)));
        }

        return grid;
    }

    /// <summary>Always fills the same number of lines, so the boxes do not jump while events arrive.</summary>
    private static Rows RenderEvents(DashboardSnapshot snapshot, int height)
    {
        ActivityEvent[] events = [.. snapshot.Events.TakeLast(height)];
        int labelWidth = GetLabelWidth(events
            .Where(entry => entry.Project is not null)
            .Select(entry => (entry.Project!, entry.Iid ?? 0)));
        List<IRenderable> lines = [.. events.Select(entry => RenderEvent(entry, labelWidth))];
        lines.AddRange(Enumerable.Repeat(Text.Empty, height - events.Length));
        return new Rows(lines);
    }

    private static StyledLine RenderEvent(ActivityEvent entry, int labelWidth)
    {
        (string symbol, Color color) = entry.Kind switch
        {
            ActivityKind.Good => (Symbols.Done, Palette.Good),
            ActivityKind.Queued => (Symbols.Waiting, Palette.Queued),
            ActivityKind.Caution => (Symbols.Caution, Palette.Caution),
            ActivityKind.Bad => (Symbols.Failed, Palette.Bad),
            _ => (Symbols.Event, Palette.Accent)
        };
        (string Text, Style? Style)[] label = entry.Project is not { } project
            ? []
            : entry.Iid is { } iid
                ? [.. Widgets.MergeRequest(project, iid, labelWidth), ("  ", null)]
                : [(project.PadRight(labelWidth), Palette.Project), ("  ", null)];
        return Widgets.Parts(
        [
            ($"{entry.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}  ", Palette.Muted),
            ($"{symbol} ", color),
            .. label,
            (entry.Text, entry.Kind is ActivityKind.Caution or ActivityKind.Bad ? color : (Style?)null)
        ]);
    }

    /// <summary>The width that lines up the text after the longest label.</summary>
    private static int GetLabelWidth(IEnumerable<(string Project, long Iid)> labels) => labels
        .Select(label => Widgets.MergeRequest(label.Project, label.Iid).Sum(part => part.Text.Length))
        .DefaultIfEmpty(0)
        .Max();

    private static IRenderable RenderKeys(DashboardMode mode) => mode switch
    {
        DashboardMode.ConfirmStop => Widgets.Parts(
            ($"  {Symbols.Caution} Stop reviewing? Reviews in progress continue at the next start.   ", Palette.Caution),
            ("S", Palette.Title),
            (" stop     ", Palette.Muted),
            ("Esc", Palette.Title),
            (" keep running", Palette.Muted)),
        DashboardMode.Stopping => Widgets.Muted("  Please wait, this can take up to 30 seconds."),
        _ => Widgets.Parts(
            ("  L", Palette.Title),
            (" full log     ", Palette.Muted),
            ("S", Palette.Title),
            (" stop", Palette.Muted))
    };

    private static (string Symbol, Color Color) GetResultStyle(JobState state) => state switch
    {
        JobState.Completed => (Symbols.Done, Palette.Good),
        JobState.Failed => (Symbols.Failed, Palette.Bad),
        JobState.Cancelled => (Symbols.Waiting, Palette.Muted),
        _ => (Symbols.Caution, Palette.Caution)
    };
}

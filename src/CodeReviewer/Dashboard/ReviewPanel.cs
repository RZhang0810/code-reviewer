using System.Globalization;
using CodeReviewer.Models;
using CodeReviewer.Review;
using CodeReviewer.Terminal;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace CodeReviewer.Dashboard;

/// <summary>Draws active reviews: one line for each, or all steps of a running one.</summary>
internal static class ReviewPanel
{
    /// <summary>Fits durations such as "12h 05m".</summary>
    public const int TimeWidth = 8;

    private const int StepWidth = 14;
    private const int NameWidth = 20;
    private const int EffortWidth = 8;
    private const int BarWidth = 24;
    private const int ShortBarWidth = 12;

    /// <summary>Lines of an expanded review.</summary>
    public static int CountLines(ReviewCard review) => 2 + review.Steps.Sum(step => 1 + GetVisibleAgents(step).Count);

    /// <param name="labelWidth">Lines up the text after the project and number.</param>
    public static IRenderable RenderLine(ReviewCard review, int labelWidth) => review.IsRunning
        ? RenderRow(
            [
                GetMarker(review),
                .. Widgets.MergeRequest(review.Project, review.Iid, labelWidth),
                ("  ", null),
                .. DescribeCurrent(review)
            ],
            review.Elapsed)
        : RenderRow(
            [
                ($"{Symbols.Waiting} ", Palette.Queued),
                .. Widgets.MergeRequest(review.Project, review.Iid, labelWidth),
                ($"  {review.Notice}", Palette.Queued),
                ($"  {Symbols.Dot}  {review.Description}", Palette.Muted)
            ],
            review.Elapsed);

    public static IEnumerable<IRenderable> RenderSteps(ReviewCard review)
    {
        yield return RenderRow(
            [
                GetMarker(review),
                .. Widgets.MergeRequest(review.Project, review.Iid),
                ($"   {review.Subject?.Title}", Palette.Strong)
            ],
            review.Elapsed);
        yield return RenderDetails(review);
        foreach (ReviewStep step in review.Steps)
        {
            yield return RenderStep(step, review.IsPaused);
            foreach (AgentLine agent in GetVisibleAgents(step))
            {
                yield return RenderAgent(agent);
            }
        }
    }

    private static (string Text, Style? Style) GetMarker(ReviewCard review) => review.IsPaused
        ? ($"{Symbols.Caution} ", Palette.Caution)
        : ($"{Symbols.Working} ", Palette.Accent);

    public static string GetSymbol(AgentActivityState state) => state switch
    {
        AgentActivityState.Done => Symbols.Done,
        AgentActivityState.Working => Symbols.Working,
        AgentActivityState.Failed => Symbols.Failed,
        _ => Symbols.Waiting
    };

    public static Color GetColor(AgentActivityState state) => state switch
    {
        AgentActivityState.Done => Palette.Good,
        AgentActivityState.Working => Palette.Accent,
        AgentActivityState.Failed => Palette.Bad,
        _ => Palette.Muted
    };

    /// <summary>Finished steps only show their result.</summary>
    private static IReadOnlyList<AgentLine> GetVisibleAgents(ReviewStep step) =>
        step.State == StepState.Working ? step.Agents : [];

    private static (string Text, Style? Style)[] DescribeCurrent(ReviewCard review)
    {
        if (review.Notice is { } notice)
        {
            return [(notice, Palette.Caution)];
        }

        if (review.Current is not { } step)
        {
            return [(review.Description, Palette.Muted)];
        }

        return
        [
            ($"{step.Name}  ", Palette.Strong),
            .. RenderProgress(step, ShortBarWidth),
            (step.Note, Palette.Muted)
        ];
    }

    private static StyledLine RenderDetails(ReviewCard review)
    {
        List<(string Text, Style? Style)> parts = [("  ", null)];
        if (review.Notice is { } notice)
        {
            parts.Add(($"{Symbols.Caution} {notice}", Palette.Caution));
            parts.Add(($"  {Symbols.Dot}  ", Palette.Line));
        }

        if (review.Subject is { } subject)
        {
            AddSubject(parts, subject);
        }

        parts.Add((review.Description, Palette.Muted));
        return Widgets.Parts([.. parts]);
    }

    private static void AddSubject(List<(string Text, Style? Style)> parts, ReviewSubject subject)
    {
        string separator = $"  {Symbols.Dot}  ";
        parts.Add((Widgets.Count(subject.Files, "file"), Palette.Muted));
        parts.Add((string.Create(CultureInfo.InvariantCulture, $"  +{subject.AddedLines}"), Palette.Good));
        parts.Add((string.Create(CultureInfo.InvariantCulture, $" -{subject.RemovedLines}"), Palette.Bad));
        parts.Add((separator, Palette.Line));
        parts.Add(($"{subject.SourceBranch} {Symbols.Arrow} {subject.TargetBranch}", Palette.Muted));
        parts.Add((separator, Palette.Line));
    }

    private static IRenderable RenderStep(ReviewStep step, bool isPaused)
    {
        // Nothing turns while the review waits for its next attempt.
        (string symbol, Style style) = isPaused && step.State == StepState.Working
            ? (Symbols.Waiting, Palette.Caution)
            : GetStyle(step.State);
        Style? name = step.State switch
        {
            StepState.Waiting => Palette.Muted,
            StepState.Working => Palette.Strong,
            _ => (Style?)null
        };
        Style note = step.State is StepState.Attention or StepState.Failed ? style : Palette.Muted;
        return RenderRow(
            [
                ($"    {symbol} ", style),
                (step.Name.PadRight(StepWidth), name),
                .. RenderProgress(step, BarWidth),
                (step.Note, note)
            ],
            step.Elapsed);
    }

    private static (string Text, Style? Style)[] RenderProgress(ReviewStep step, int width) =>
        step.Progress is { } progress ? [.. Widgets.Bar(progress.Done, progress.Total, width), ("  ", null)] : [];

    private static IRenderable RenderAgent(AgentLine agent) => RenderRow(
        [
            ($"        {GetSymbol(agent.State)} ", GetColor(agent.State)),
            (agent.Name.PadRight(NameWidth), null),
            (agent.Effort.PadRight(EffortWidth), Palette.Muted),
            (agent.Status, agent.State == AgentActivityState.Failed ? Palette.Bad : Palette.Muted)
        ],
        agent.Elapsed);

    private static IRenderable RenderRow((string Text, Style? Style)[] parts, TimeSpan? elapsed) => Widgets.Spread(
        Widgets.Parts(parts),
        Widgets.Muted(elapsed is { } time ? Widgets.Duration(time) : string.Empty),
        TimeWidth);

    private static (string Symbol, Style Style) GetStyle(StepState state) => state switch
    {
        StepState.Working => (Symbols.Working, Palette.Accent),
        StepState.Done => (Symbols.Done, Palette.Good),
        StepState.Attention => (Symbols.Caution, Palette.Caution),
        StepState.Failed => (Symbols.Failed, Palette.Bad),
        _ => (Symbols.Waiting, Palette.Muted)
    };
}

using System.Text;
using System.Text.Json;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Commands;

/// <summary>
/// Saved evidence for a question: the merge request, the thread of the question and the review history. Internal and
/// system notes are left out. All text is untrusted and not redacted yet.
/// </summary>
internal sealed record QuestionEvidence(string Question, string MergeRequest, string Thread, string History)
{
    public const int MaxReviews = 3;

    private const int MaxQuestionLength = 20_000;
    private const int MaxMergeRequestLength = 40_000;
    private const int MaxThreadLength = 80_000;
    private const int MaxHistoryLength = 200_000;
    private const int MaxNoteLength = 8_000;
    private const int MaxLaterNotes = 30;
    private const int MaxFindings = 100;
    private const int MaxListItems = 50;

    public static QuestionEvidence Create(
        CommandContext context,
        string question,
        GitLabDiscussion discussion,
        IReadOnlyList<ReviewOutcome> outcomes,
        IReadOnlyList<Finding> findings) =>
        new(
            question,
            DescribeMergeRequest(context.MergeRequest),
            DescribeThread(context, discussion, findings),
            DescribeHistory(outcomes, findings));

    /// <summary>Adds the evidence blocks that both answer prompts use.</summary>
    public CommandPrompt AddTo(CommandPrompt prompt) => prompt
        .AddData("question", Question, MaxQuestionLength)
        .AddData("mergeRequest", MergeRequest, MaxMergeRequestLength)
        .AddData("thread", Thread, MaxThreadLength)
        .AddData("history", History, MaxHistoryLength);

    private static string DescribeMergeRequest(GitLabMergeRequest mergeRequest) =>
        $"""
        Title: {mergeRequest.Title.ReplaceLineEndings(" ")}
        State: {mergeRequest.State}{(mergeRequest.Draft ? " (draft)" : string.Empty)}
        Target branch: {mergeRequest.TargetBranch.ReplaceLineEndings(" ")}
        Source branch: {mergeRequest.SourceBranch?.ReplaceLineEndings(" ")}
        Current head commit: {mergeRequest.Sha}

        Description:
        | {mergeRequest.Description?.ReplaceLineEndings("\n| ")}
        """;

    private static string DescribeThread(
        CommandContext context,
        GitLabDiscussion discussion,
        IReadOnlyList<Finding> findings)
    {
        List<GitLabNote> notes = discussion.Notes
            .Where(note => !note.System && !note.Internal && note.Id != context.Note.Id)
            .ToList();
        StringBuilder text = new();
        Finding? finding = findings.FirstOrDefault(item => item.DiscussionId == discussion.Id);
        if (finding is not null)
        {
            text.Append($"This thread is about finding {finding.IssueId}.\n");
        }

        if (discussion.Notes.FirstOrDefault(note => note.Position is not null)?.Position is GitLabPosition position)
        {
            string side = position.NewLine is null ? "old" : "new";
            string? path = position.NewPath ?? position.OldPath;
            text.Append($"This thread is attached to {path?.ReplaceLineEndings(" ")}, ");
            text.Append($"line {position.NewLine ?? position.OldLine} on the {side} side, at commit {position.HeadSha}.\n");
        }

        // The first note says what the thread is about, and the newest ones are closest to the question.
        IEnumerable<GitLabNote> selected = notes.Take(1).Concat(notes.Skip(1).TakeLast(MaxLaterNotes));
        foreach (GitLabNote note in selected)
        {
            bool isBot = note.Author?.Id == context.Project.Bot.UserId;
            string author = isBot ? "review bot" : note.Author?.Username ?? "unknown";
            string body = note.Body.Length > MaxNoteLength ? note.Body[..MaxNoteLength] + " (shortened)" : note.Body;
            text.Append($"\n{author}, {note.CreatedAt:yyyy-MM-dd HH:mm} UTC:\n| {body.ReplaceLineEndings("\n| ")}\n");
        }

        return text.ToString();
    }

    private static string DescribeHistory(IReadOnlyList<ReviewOutcome> outcomes, IReadOnlyList<Finding> findings)
    {
        if (outcomes.Count == 0 && findings.Count == 0)
        {
            return string.Empty;
        }

        object history = new
        {
            Reviews = outcomes.Take(MaxReviews).Select(DescribeOutcome),
            Findings = findings
                .OrderBy(finding => finding.Status)
                .ThenBy(finding => finding.Priority)
                .Take(MaxFindings)
                .Select(finding => DescribeFinding(finding, outcomes))
        };
        return JsonSerializer.Serialize(history, JsonDefaults.Indented);
    }

    private static object DescribeOutcome(ReviewOutcome outcome) => new
    {
        outcome.FinishedAt,
        outcome.State,
        outcome.Depth,
        Scope = outcome.EffectiveScope,
        outcome.RequestedScope.Focus,
        HeadCommit = outcome.Revision.HeadSha,
        BaseCommit = outcome.Revision.BaseSha,
        outcome.IncompleteReasons,
        outcome.Coverage.EligibleFiles,
        outcome.Coverage.ReviewedFiles,
        MissingFiles = outcome.Coverage.MissingFiles.Take(MaxListItems),
        Excluded = outcome.Coverage.Excluded.Take(MaxListItems),
        outcome.Metadata,
        outcome.Uncertainties,
        outcome.Rechecks,
        Diagnostics = outcome.Diagnostics.Checks.Select(check => new
        {
            check.Name,
            check.State,
            check.Summary,
            Messages = check.Messages.Take(MaxListItems)
        })
    };

    private static object DescribeFinding(Finding finding, IReadOnlyList<ReviewOutcome> outcomes) => new
    {
        finding.IssueId,
        finding.Priority,
        finding.Blocking,
        finding.Status,
        finding.Title,
        finding.Location.Path,
        finding.Location.StartLine,
        finding.Location.EndLine,
        finding.Symbol,
        finding.RootCause,
        finding.Scenario,
        finding.Expected,
        finding.Actual,
        finding.Impact,
        finding.Evidence,
        finding.SuggestedFix,
        finding.Contributors,
        LocationCommit = finding.LastSeenHeadSha,
        // A review can save a new location before its outcome. An older location cannot date that confirmation.
        LastConfirmedAtCommit = outcomes.FirstOrDefault(outcome => outcome.Findings.Any(item =>
            item.IssueId == finding.IssueId && item.LastSeenHeadSha == finding.LastSeenHeadSha))?.Revision.HeadSha
            ?? finding.LastSeenHeadSha
    };
}

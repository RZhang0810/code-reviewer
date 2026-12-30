using System.Globalization;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;
using CodeReviewer.Secrets;

namespace CodeReviewer.Review;

/// <summary>
/// Writes prior findings and discussions. The verifier reads these files too, so they never say which model reported
/// or verified something, and this reviewer's own comments are described instead of quoted.
/// </summary>
internal sealed class DiscussionEvidence(ReviewerSettings settings, ISecretRedactor redactor)
{
    private const int MaxNoteCharacters = 20_000;
    private const int MaxFindingCharacters = 8000;
    private const string HiddenModel = "[model]";

    public async Task WriteAsync(EvidenceWriter writer, EvidenceSources sources, CancellationToken cancellationToken)
    {
        DiscussionOwnership ownership = new(sources.Project.Bot, sources.Publications, sources.Findings);
        Dictionary<string, GitLabDiscussion> byIssue = new(StringComparer.Ordinal);
        List<GitLabDiscussion> others = [];
        foreach (GitLabDiscussion discussion in sources.Discussions)
        {
            if (ownership.FindingOf(discussion) is Finding finding)
            {
                byIssue[finding.IssueId] = discussion;
            }
            else
            {
                others.Add(discussion);
            }
        }

        await WriteFindingsAsync(writer, sources, ownership, byIssue, cancellationToken);
        await WriteDiscussionsAsync(writer, sources, ownership, others, cancellationToken);
    }

    private async Task WriteFindingsAsync(
        EvidenceWriter writer,
        EvidenceSources sources,
        DiscussionOwnership ownership,
        Dictionary<string, GitLabDiscussion> byIssue,
        CancellationToken cancellationToken)
    {
        if (sources.Findings.Count == 0)
        {
            writer.AddNote("This reviewer has no earlier findings on the merge request.");
            return;
        }

        HashSet<string> rechecked = sources.Scope.Rechecked.Select(finding => finding.IssueId).ToHashSet(StringComparer.Ordinal);
        EvidenceText text = new(redactor);
        text.Line("Earlier findings of this reviewer with their discussion state and every human reply. Respect decisions");
        text.Line("recorded in replies. Resolving a thread alone does not explain why it was resolved.");
        foreach (Finding finding in sources.Findings
            .OrderByDescending(finding => rechecked.Contains(finding.IssueId))
            .ThenBy(finding => finding.Status)
            .ThenBy(finding => finding.Priority)
            .ThenBy(finding => finding.IssueId, StringComparer.Ordinal))
        {
            text.Section($"Finding {finding.IssueId}");
            if (rechecked.Contains(finding.IssueId))
            {
                text.Line("Assigned to the recheck verifier. This does not change the scope for new findings.");
            }

            WriteFinding(text, finding);
            WriteThread(text, finding, byIssue.GetValueOrDefault(finding.IssueId), ownership);
        }

        await writer.WriteTextAsync(
            "prior-findings",
            "Earlier findings of this reviewer with status, discussion state and human replies",
            text,
            cancellationToken);
    }

    private static void WriteFinding(EvidenceText text, Finding finding)
    {
        text.Field("Status", finding.Status.ToString());
        text.Field("Priority", $"{finding.Priority}{(finding.Blocking ? ", blocking" : string.Empty)}");
        text.Field("Category", finding.Category);
        text.Field("Recorded location", DescribeLocation(finding.Location));
        text.Field("Symbol", finding.Symbol);
        text.Field("Head commit for this location", finding.LastSeenHeadSha);
        text.Field("Title", finding.Title);
        WriteBlock(text, "Root cause", finding.RootCause);
        WriteBlock(text, "Scenario", finding.Scenario);
        WriteBlock(text, "Expected", finding.Expected);
        WriteBlock(text, "Actual", finding.Actual);
        WriteBlock(text, "Impact", finding.Impact);
        WriteBlock(text, "Evidence", finding.Evidence);
        WriteBlock(text, "Suggested fix", finding.SuggestedFix);
    }

    private static void WriteBlock(EvidenceText text, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            text.Line($"{name}:");
            text.Quote(value, MaxFindingCharacters);
        }
    }

    private static void WriteThread(
        EvidenceText text,
        Finding finding,
        GitLabDiscussion? discussion,
        DiscussionOwnership ownership)
    {
        if (discussion is null)
        {
            text.Field("Discussion", finding.DiscussionId is null
                ? "not published as a thread"
                : "the thread no longer exists in GitLab");
            return;
        }

        text.Field("Discussion", DescribeResolution(discussion, ownership));
        List<GitLabNote> replies = discussion.Notes
            .Where(note => IsVisible(note) && !ownership.IsBot(note.Author))
            .ToList();
        if (replies.Count == 0)
        {
            text.Line("No person replied.");
        }

        foreach (GitLabNote reply in replies)
        {
            text.Line($"Reply by {DescribeAuthor(reply.Author)} on {FormatTime(reply.CreatedAt)}:");
            text.Quote(reply.Body, MaxNoteCharacters);
        }
    }

    private async Task WriteDiscussionsAsync(
        EvidenceWriter writer,
        EvidenceSources sources,
        DiscussionOwnership ownership,
        List<GitLabDiscussion> discussions,
        CancellationToken cancellationToken)
    {
        EvidenceText text = new(redactor);
        text.Line("Other discussions on the merge request, oldest first. Internal notes, system notes and this reviewer's");
        text.Line("summary and command replies are left out. Threads of its findings are in prior-findings.");
        int number = 0;
        foreach (GitLabDiscussion discussion in discussions
            .Where(discussion => discussion.Notes.Count > 0 && !discussion.Notes[0].Internal)
            .OrderBy(discussion => discussion.Notes[0].CreatedAt))
        {
            List<GitLabNote> notes = discussion.Notes
                .Where(note => IsVisible(note) && ownership.KindOf(note) is null)
                .ToList();
            if (notes.Count > 0)
            {
                WriteDiscussion(text, ++number, discussion, notes, sources.Revision, ownership);
            }
        }

        if (number == 0)
        {
            writer.AddNote("The merge request has no other relevant discussions.");
            return;
        }

        await writer.WriteTextAsync(
            "discussions",
            "Other human and bot discussions with their resolution state",
            text,
            cancellationToken);
    }

    private void WriteDiscussion(
        EvidenceText text,
        int number,
        GitLabDiscussion discussion,
        List<GitLabNote> notes,
        RevisionIdentity revision,
        DiscussionOwnership ownership)
    {
        text.Section($"Discussion {number}");
        text.Field("State", DescribeResolution(discussion, ownership));
        if (discussion.Notes[0].Position is GitLabPosition position)
        {
            text.Field("Position", DescribePosition(position, revision));
        }

        foreach (GitLabNote note in notes)
        {
            bool sameAccount = ownership.IsBot(note.Author);
            string account = sameAccount ? " (automated comment, not from this reviewer)" : string.Empty;
            text.Line($"{DescribeAuthor(note.Author)}{account} on {FormatTime(note.CreatedAt)}:");
            text.Quote(sameAccount ? HideModels(note.Body) : note.Body, MaxNoteCharacters);
        }
    }

    /// <summary>An older reviewer on the same bot account may have named the models that are still in use.</summary>
    private string HideModels(string body)
    {
        foreach (AgentSettings agent in settings.Models.Agents.Values)
        {
            foreach (string name in new[] { agent.DisplayName, agent.Model }.Where(name => name.Length > 0))
            {
                body = body.Replace(name, HiddenModel, StringComparison.OrdinalIgnoreCase);
            }
        }

        return body;
    }

    private static bool IsVisible(GitLabNote note) => !note.System && !note.Internal;

    private static string DescribeResolution(GitLabDiscussion discussion, DiscussionOwnership ownership)
    {
        if (!discussion.IsResolvable)
        {
            return "a comment that cannot be resolved";
        }

        if (discussion.IsUnresolved)
        {
            return "unresolved";
        }

        // Replies added after resolution can name their own authors as resolvers.
        GitLabUser? resolver = discussion.Notes.FirstOrDefault(note => note.Resolvable)?.ResolvedBy;
        return resolver switch
        {
            null => "resolved, GitLab does not say by whom",
            _ when ownership.IsBot(resolver) => "resolved by this reviewer's bot account",
            _ => $"resolved by {DescribeAuthor(resolver)}"
        };
    }

    private static string DescribeAuthor(GitLabUser? user) => user switch
    {
        null => "an unknown author",
        { Bot: true } => $"@{user.Username} (bot)",
        _ => $"@{user.Username}"
    };

    private static string DescribeLocation(CodeLocation location)
    {
        string side = location.Side == DiffSide.New ? "new" : "old";
        string lines = (location.StartLine, location.EndLine) switch
        {
            (null, _) => "whole file",
            (int start, int end) when end != start => $"{side} lines {start}-{end}",
            (int start, _) => $"{side} line {start}"
        };
        return $"{location.Path}, {lines}";
    }

    private static string DescribePosition(GitLabPosition position, RevisionIdentity revision)
    {
        string path = position.NewPath ?? position.OldPath ?? "unknown file";
        string line = position switch
        {
            { NewLine: int newLine } => $", new line {newLine}",
            { OldLine: int oldLine } => $", old line {oldLine}",
            _ => string.Empty
        };
        string age = string.Equals(position.HeadSha, revision.HeadSha, StringComparison.Ordinal)
            ? "at the reviewed commit"
            : $"at commit {position.HeadSha ?? "unknown"}, not the reviewed one";
        return $"{path}{line}, {age}";
    }

    private static string FormatTime(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
}

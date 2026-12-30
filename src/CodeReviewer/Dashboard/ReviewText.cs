using CodeReviewer.Models;
using CodeReviewer.Terminal;

namespace CodeReviewer.Dashboard;

/// <summary>Short words for reviews and agents.</summary>
internal static class ReviewText
{
    /// <summary>Depth and scope.</summary>
    public static string DescribeKind(ReviewJob job)
    {
        string depth = job.Request.Depth == ReviewDepth.InDepth ? "in-depth" : "general";
        string scope = (job.EffectiveScope ?? job.Request.Scope.Kind).ToString().ToLowerInvariant();
        return $"{depth} {Symbols.Dot} {scope}";
    }

    /// <summary>Depth, scope and commit.</summary>
    public static string Describe(ReviewJob job) => job.Revision is null
        ? DescribeKind(job)
        : $"{DescribeKind(job)} {Symbols.Dot} {job.Revision.ShortHead}";

    public static string Describe(AgentActivityEntry entry, ReviewerOutcome? result) => entry.State switch
    {
        AgentActivityState.Waiting => "waiting for its turn",
        AgentActivityState.Working => DescribeWork(entry),
        AgentActivityState.Failed => entry.Problem ?? "failed",
        _ when result is not null => Widgets.Count(result.CandidateCount, "candidate"),
        _ when entry.IsSecondOpinion => "gave a second opinion",
        _ => "done"
    };

    /// <summary>The place in the queue, starting with 1.</summary>
    public static string DescribeQueue(int position) => position switch
    {
        1 => "queued, next in line",
        _ => $"queued, number {position} in line"
    };

    /// <summary>Summarizes a finished review. The published summary has the details.</summary>
    public static string Describe(ReviewJob job, ReviewOutcome? outcome, int maxReplacements) => job.State switch
    {
        JobState.Completed => outcome is null ? "completed" : DescribeFindings(outcome),
        JobState.Partial => outcome is null ? "partial" : $"partial, {DescribeFindings(outcome)}",
        JobState.Cancelled => "cancelled",
        JobState.Superseded when job.ReplacementOrdinal >= maxReplacements => "stopped, request a new review",
        JobState.Superseded => "stopped, the merge request changed",
        _ => "failed"
    };

    private static string DescribeFindings(ReviewOutcome outcome)
    {
        if (outcome.EffectiveScope == ReviewScopeKind.Recheck)
        {
            int open = outcome.Rechecks.Count(result => result.Verdict == RecheckVerdict.StillPresent);
            return $"{open} of {outcome.Rechecks.Count} still present";
        }

        int blocking = outcome.Findings.Count(finding => finding.Blocking);
        string findings = outcome.Findings.Count == 0 ? "no findings" : Widgets.Count(outcome.Findings.Count, "finding");
        return blocking == 0 ? findings : $"{findings}, {blocking} blocking";
    }

    private static string DescribeWork(AgentActivityEntry entry) => (entry.Role, entry.JobId) switch
    {
        (AgentRole.Dispatcher, _) => "reading the request",
        (AgentRole.FinalCheck, _) => "doing the final check before the merge",
        (_, null) => "answering a question",
        (AgentRole.Verifier, _) => entry.IsSecondOpinion ? "giving a second opinion" : "verifying",
        _ => "reviewing"
    };
}

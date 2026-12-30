using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Publication;

/// <summary>Reads what saved outcomes and current discussions establish about findings.</summary>
internal static class FindingEvidence
{
    /// <summary>Only the first note identifies the resolver. Later replies can name their own authors instead.</summary>
    public static ThreadResolution ReadResolution(GitLabDiscussion thread, long botUserId)
    {
        if (!thread.IsResolvable || thread.IsUnresolved)
        {
            return ThreadResolution.Unresolved;
        }

        return thread.Notes[0].ResolvedBy switch
        {
            { } user when user.Id == botUserId => ThreadResolution.ByReviewer,
            { Id: > 0, Bot: false } => ThreadResolution.ByPerson,
            _ => ThreadResolution.Unattributed
        };
    }

    /// <summary>
    /// Returns the finding's latest status. The saved record decides when a person dismissed the finding, or when its
    /// last run has no outcome, because that run is newer than the evidence in older outcomes.
    /// </summary>
    public static FindingStatus ReadStatus(Finding finding, IReadOnlyList<ReviewOutcome> outcomesNewestFirst)
    {
        bool savedIsNewest = outcomesNewestFirst.All(outcome => outcome.JobId != finding.LastJobId);
        return finding.Status == FindingStatus.Dismissed || savedIsNewest
            ? finding.Status
            : FindLatest(finding.IssueId, outcomesNewestFirst) ?? finding.Status;
    }

    public static bool Mentions(ReviewOutcome outcome, string issueId) =>
        outcome.Rechecks.Any(result => result.IssueId == issueId)
        || outcome.Findings.Any(finding => finding.IssueId == issueId);

    public static bool IsBlocking(Finding finding) => finding.Blocking || finding.Priority <= FindingPriority.P1;

    /// <summary>
    /// Returns null when no outcome mentions the finding. A review that did not report it again is not proof of a fix,
    /// so silence never changes a status.
    /// </summary>
    private static FindingStatus? FindLatest(string issueId, IEnumerable<ReviewOutcome> outcomesNewestFirst)
    {
        foreach (ReviewOutcome outcome in outcomesNewestFirst)
        {
            RecheckResult? recheck = outcome.Rechecks.FirstOrDefault(result => result.IssueId == issueId);
            if (recheck is not null)
            {
                return ToStatus(recheck.Verdict);
            }

            Finding? finding = outcome.Findings.FirstOrDefault(candidate => candidate.IssueId == issueId);
            if (finding is not null)
            {
                return finding.Status;
            }
        }

        return null;
    }

    private static FindingStatus ToStatus(RecheckVerdict verdict) => verdict switch
    {
        RecheckVerdict.Fixed => FindingStatus.Fixed,
        RecheckVerdict.StillPresent => FindingStatus.Open,
        RecheckVerdict.IntentionallyDismissed => FindingStatus.Dismissed,
        _ => FindingStatus.Uncertain
    };
}

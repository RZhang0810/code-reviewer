namespace CodeReviewer.Commands;

/// <summary>Compares a review request with the saved history. It is pure and reads nothing.</summary>
internal static class RepeatPolicy
{
    private static readonly char[] FocusPunctuation = ['`', '"', '\'', '.', ',', ';', ':', '/'];

    /// <summary>Only a complete, published review can make a new request unnecessary.</summary>
    public static bool IsEligible(ReviewOutcome outcome) =>
        outcome.State == JobState.Completed && outcome.PublicationCompleted;

    /// <summary>True when the outcome already answers the request on exactly this revision.</summary>
    public static bool Covers(ReviewOutcome outcome, RevisionIdentity revision, ReviewRequest request) =>
        IsEligible(outcome)
        && outcome.Revision == revision
        && outcome.Depth >= request.Depth
        && CoversScope(outcome, request.Scope);

    /// <summary>True when the last review did not finish its work, so the new request is a retry.</summary>
    /// <param name="jobs">Jobs of the merge request, newest first.</param>
    /// <param name="currentJobId">The job that is being admitted now.</param>
    public static bool IsRetryOfIncompleteWork(IReadOnlyList<ReviewJob> jobs, Guid currentJobId)
    {
        ReviewJob? last = jobs.FirstOrDefault(job =>
            job.Id != currentJobId && job.State is not (JobState.Declined or JobState.Admitting));
        return last?.State is JobState.Partial or JobState.Failed or JobState.Cancelled or JobState.Superseded;
    }

    /// <summary>
    /// A full review contains every other scope. Focused reviews match only on the same area. An incremental review
    /// never moves the baseline, so a second one on the same revision would read the same changes again.
    /// </summary>
    private static bool CoversScope(ReviewOutcome outcome, ReviewScope requested) => outcome.EffectiveScope switch
    {
        ReviewScopeKind.Full => requested.Kind != ReviewScopeKind.Recheck,
        ReviewScopeKind.Focused => requested.Kind == ReviewScopeKind.Focused
            && NormalizeFocus(outcome.RequestedScope.Focus) == NormalizeFocus(requested.Focus),
        ReviewScopeKind.Incremental => requested.Kind == ReviewScopeKind.Incremental,
        _ => false
    };

    private static string NormalizeFocus(string? focus)
    {
        IEnumerable<string> words = (focus ?? string.Empty)
            .Replace('\\', '/')
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Trim(FocusPunctuation).ToLowerInvariant())
            .Where(word => word.Length > 0);
        return string.Join(' ', words);
    }
}

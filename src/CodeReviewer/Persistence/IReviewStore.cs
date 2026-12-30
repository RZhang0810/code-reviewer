namespace CodeReviewer.Persistence;

/// <summary>Results, findings, outcomes and baselines of reviews.</summary>
public interface IReviewStore
{
    /// <summary>Inserts or replaces one reviewer's result for a job.</summary>
    Task SaveReviewerAsync(Guid jobId, ReviewerRecord record, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReviewerRecord>> ListReviewersAsync(Guid jobId, CancellationToken cancellationToken);

    Task SaveVerificationAsync(Guid jobId, VerificationRecord record, CancellationToken cancellationToken);

    Task<IReadOnlyList<VerificationRecord>> ListVerificationsAsync(Guid jobId, CancellationToken cancellationToken);

    Task SaveDiagnosticsAsync(Guid jobId, DiagnosticsReport report, CancellationToken cancellationToken);

    Task<DiagnosticsReport?> GetDiagnosticsAsync(Guid jobId, CancellationToken cancellationToken);

    Task SaveTurnAsync(AgentTurnRecord record, CancellationToken cancellationToken);

    /// <summary>Inserts or updates a finding by merge request and stable issue ID.</summary>
    Task SaveFindingAsync(Finding finding, CancellationToken cancellationToken);

    Task<IReadOnlyList<Finding>> ListFindingsAsync(MergeRequestKey mergeRequest, CancellationToken cancellationToken);

    /// <summary>Inserts or replaces the job's outcome.</summary>
    Task SaveOutcomeAsync(ReviewOutcome outcome, CancellationToken cancellationToken);

    Task<ReviewOutcome?> GetOutcomeAsync(Guid jobId, CancellationToken cancellationToken);

    /// <summary>All outcomes for a merge request, newest first, including reviews without findings.</summary>
    Task<IReadOnlyList<ReviewOutcome>> ListOutcomesAsync(
        MergeRequestKey mergeRequest,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>
    /// Saves the baseline only when the job is still running, owned by <paramref name="owner"/> and on the same head
    /// commit, and its saved outcome is a completed, published full review. Returns false otherwise.
    /// </summary>
    Task<bool> TryAdvanceBaselineAsync(ReviewBaseline baseline, string owner, CancellationToken cancellationToken);

    /// <summary>The newest baseline with at least this depth.</summary>
    Task<ReviewBaseline?> GetBaselineAsync(
        MergeRequestKey mergeRequest,
        ReviewDepth minimumDepth,
        CancellationToken cancellationToken);
}

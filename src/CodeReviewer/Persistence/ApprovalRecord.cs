namespace CodeReviewer.Persistence;

/// <summary>Only approvals initiated by this installation are eligible for withdrawal.</summary>
internal sealed record ApprovalRecord(
    Guid JobId,
    RevisionIdentity Revision,
    ApprovalState State,
    DateTimeOffset AttemptedAt,
    string? Failure = null);

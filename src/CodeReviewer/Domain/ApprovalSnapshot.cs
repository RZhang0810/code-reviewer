namespace CodeReviewer.Domain;

/// <summary>Approval state. <see cref="Available"/> is false when GitLab did not return usable data.</summary>
public sealed record ApprovalSnapshot(
    bool Available,
    bool Satisfied,
    int Required,
    int Remaining,
    IReadOnlyList<string> ApprovedBy);

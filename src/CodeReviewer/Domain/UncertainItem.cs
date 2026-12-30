namespace CodeReviewer.Domain;

/// <summary>An unresolved question from verification. It is never published as a confirmed defect.</summary>
public sealed record UncertainItem(
    string Title,
    CodeLocation? Location,
    FindingPriority Priority,
    string Reason,
    bool PotentialBlocker);

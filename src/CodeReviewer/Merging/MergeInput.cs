using CodeReviewer.Persistence;
using CodeReviewer.Publication;

namespace CodeReviewer.Merging;

/// <summary>Everything the fixed checks look at, read from GitLab and the database a moment ago.</summary>
internal sealed record MergeInput(
    MergeRequestFacts Facts,
    ApprovalDecision Decision,
    ApprovalRecord? Approval,
    ReviewJob? ActiveJob);

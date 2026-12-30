namespace CodeReviewer.Domain;

/// <summary>Current GitLab facts about a merge request, read without running a model.</summary>
public sealed record MergeRequestSnapshot
{
    /// <summary><c>opened</c>, <c>closed</c>, <c>locked</c> or <c>merged</c>.</summary>
    public required string State { get; init; }
    public required RevisionIdentity? Revision { get; init; }
    public required bool Draft { get; init; }

    /// <summary>Null while GitLab is still checking.</summary>
    public required bool? HasConflicts { get; init; }
    public required string DetailedMergeStatus { get; init; }
    public required CiSnapshot Ci { get; init; }
    public required ApprovalSnapshot Approvals { get; init; }
    public required int OpenDiscussions { get; init; }
    public required bool DiscussionsMustBeResolved { get; init; }

    /// <summary>Data that could not be read. Any entry prevents a Ready recommendation.</summary>
    public required IReadOnlyList<string> Unavailable { get; init; }
    public required DateTimeOffset ReadAt { get; init; }

    public bool IsOpen => string.Equals(State, "opened", StringComparison.Ordinal);
}

namespace CodeReviewer.Review;

/// <summary>Overview of one evidence directory. It holds no model names and no local paths.</summary>
internal sealed record EvidenceManifest
{
    public required string Notice { get; init; }
    public required RevisionIdentity Revision { get; init; }
    public required ReviewDepth Depth { get; init; }
    public required ReviewScopeKind RequestedScope { get; init; }
    public required ReviewScopeKind EffectiveScope { get; init; }
    public string? ScopeNote { get; init; }

    /// <summary>For an incremental review, the head commit of the last complete full review.</summary>
    public string? IncrementalFromSha { get; init; }
    public required int ChangedFiles { get; init; }
    public required int EligibleFilesInScope { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }

    /// <summary>Content that is missing and makes the coverage partial.</summary>
    public required IReadOnlyList<string> Gaps { get; init; }

    /// <summary>File name to description.</summary>
    public required IReadOnlyDictionary<string, string> Files { get; init; }
}

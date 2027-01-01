using System.Text.Json;

namespace CodeReviewer.Review.Wire;

/// <summary>One answer of a reviewer. Candidates are read one by one, so a malformed one does not lose the others.</summary>
internal sealed record ReviewerResponse
{
    public required int SchemaVersion { get; init; }
    public required string Revision { get; init; }
    public required string Scope { get; init; }
    public required string CompletionState { get; init; }

    /// <summary>True when every eligible file outside <see cref="SkippedFiles"/> was inspected, without listing them.</summary>
    public required bool AllOtherFilesInspected { get; init; }
    public required IReadOnlyList<string> InspectedFiles { get; init; }
    public required IReadOnlyList<WireSkippedFile> SkippedFiles { get; init; }
    public required IReadOnlyList<string> Limitations { get; init; }
    public required IReadOnlyList<JsonElement> Candidates { get; init; }
    public required IReadOnlyList<WireWithdrawal> WithdrawnCandidates { get; init; }
    public required bool MoreFindingsRemain { get; init; }
    public required WireMetadata Metadata { get; init; }
}

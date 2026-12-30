namespace CodeReviewer.Domain;

/// <summary>The adjudicated decision for one candidate after primary and any alternate verification.</summary>
public sealed record CandidateVerdict
{
    public required string CandidateId { get; init; }
    public required FindingDisposition Disposition { get; init; }
    public required FindingPriority Priority { get; init; }
    public required string Reason { get; init; }

    /// <summary>The retained candidate when <see cref="Disposition"/> is Duplicate.</summary>
    public string? DuplicateOf { get; init; }

    /// <summary>The verifier's own trace of the failure, used in the published discussion.</summary>
    public string? Scenario { get; init; }

    /// <summary>A corrected fix when the reviewer's suggestion does not address the cause.</summary>
    public string? VerifiedFix { get; init; }
    public bool FixAddressesCause { get; init; }

    /// <summary>True when primary and alternate verifiers still disagree materially.</summary>
    public bool Disputed { get; init; }
}

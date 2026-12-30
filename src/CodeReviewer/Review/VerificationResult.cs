namespace CodeReviewer.Review;

/// <summary>The settled result of the verification stage.</summary>
internal sealed record VerificationResult
{
    public required VerificationOutcome Outcome { get; init; }

    /// <summary>One final verdict per candidate. Empty when no verifier worked and every candidate is withheld.</summary>
    public required IReadOnlyDictionary<string, CandidateVerdict> Verdicts { get; init; }
    public required MetadataAssessment Metadata { get; init; }

    /// <summary>Display name of the verifier that made the first decisions. Null when none was needed or none worked.</summary>
    public string? PrimaryName { get; init; }

    /// <summary>Candidates on which the alternate verifier agreed with the primary one.</summary>
    public required IReadOnlySet<string> ConfirmedTwice { get; init; }

    /// <summary>Candidates that nobody could verify.</summary>
    public int WithheldCandidates { get; init; }
}

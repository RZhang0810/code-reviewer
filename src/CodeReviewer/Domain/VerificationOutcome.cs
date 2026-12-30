namespace CodeReviewer.Domain;

public sealed record VerificationOutcome
{
    /// <summary>True when every candidate has exactly one valid decision and every required second opinion arrived.</summary>
    public required bool Completed { get; init; }
    public string? FailureReason { get; init; }
    public string? PrimaryVerifier { get; init; }
    public string? AlternateVerifier { get; init; }

    /// <summary>How many candidates went to the alternate verifier.</summary>
    public int SecondOpinions { get; init; }
    public AgentSettingsReport? Requested { get; init; }
    public AgentSettingsReport? Effective { get; init; }
    public required IReadOnlyDictionary<FindingDisposition, int> Counts { get; init; }
}

namespace CodeReviewer.Persistence;

/// <summary>Saved decisions of one verifier in one job.</summary>
/// <param name="AgentKey">The verifier.</param>
/// <param name="IsAlternate">True for the second opinion.</param>
/// <param name="Verdicts">One decision per assigned candidate.</param>
/// <param name="Rechecks">Set only for rechecks.</param>
/// <param name="Metadata">The verified title and description assessment.</param>
/// <param name="Requested">Requested settings.</param>
/// <param name="Effective">Settings the CLI confirmed.</param>
public sealed record VerificationRecord(
    string AgentKey,
    bool IsAlternate,
    IReadOnlyList<CandidateVerdict> Verdicts,
    IReadOnlyList<RecheckResult> Rechecks,
    MetadataAssessment Metadata,
    AgentSettingsReport Requested,
    AgentSettingsReport? Effective);

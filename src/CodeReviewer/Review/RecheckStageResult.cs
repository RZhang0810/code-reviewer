namespace CodeReviewer.Review;

/// <param name="Issues">The earlier findings that were checked.</param>
/// <param name="Results">One settled result per issue.</param>
/// <param name="Uncertainties">Issues that verification could not settle.</param>
/// <param name="Outcome">Verifiers, settings and completeness.</param>
internal sealed record RecheckStageResult(
    IReadOnlyList<Finding> Issues,
    IReadOnlyList<RecheckResult> Results,
    IReadOnlyList<UncertainItem> Uncertainties,
    VerificationOutcome Outcome);

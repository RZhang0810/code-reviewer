namespace CodeReviewer.Persistence;

/// <summary>A reviewer's validated result with its private candidate mapping, saved so a restart does not repeat it.</summary>
public sealed record ReviewerRecord(
    ReviewerOutcome Outcome,
    IReadOnlyList<CandidateFinding> Candidates,
    MetadataAssessment Metadata);

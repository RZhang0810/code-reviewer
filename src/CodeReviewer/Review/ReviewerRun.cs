using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <param name="Record">The result to save.</param>
/// <param name="MayRecover">True when a failed reviewer could succeed in another attempt.</param>
/// <param name="Turns">Model turns that the reviewer needed.</param>
/// <param name="PreExistingCount">Findings dropped because the reviewer said that the merge request did not introduce them.</param>
internal sealed record ReviewerRun(ReviewerRecord Record, bool MayRecover, int Turns = 0, int PreExistingCount = 0);

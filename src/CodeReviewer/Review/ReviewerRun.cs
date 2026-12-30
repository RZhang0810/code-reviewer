using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <param name="Record">The result to save.</param>
/// <param name="MayRecover">True when a failed reviewer could succeed in another attempt.</param>
internal sealed record ReviewerRun(ReviewerRecord Record, bool MayRecover);

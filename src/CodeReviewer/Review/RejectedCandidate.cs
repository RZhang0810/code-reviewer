namespace CodeReviewer.Review;

/// <summary>A proposed finding that failed validation and still has to be corrected or withdrawn by its reviewer.</summary>
/// <param name="LocalId">The reviewer's own ID, or a position when the ID could not be read.</param>
/// <param name="Title">The title when it could be read. It identifies the finding after its ID had to change.</param>
/// <param name="Problem">What must be corrected.</param>
/// <param name="DuplicateId">True when another accepted finding already uses the ID.</param>
internal sealed record RejectedCandidate(string LocalId, string? Title, string Problem, bool DuplicateId = false)
{
    public bool IsResolvedBy(CandidateFinding candidate) =>
        (!DuplicateId && string.Equals(LocalId, candidate.CandidateId, StringComparison.OrdinalIgnoreCase))
        || (Title is not null && string.Equals(Title, candidate.Title, StringComparison.OrdinalIgnoreCase));
}

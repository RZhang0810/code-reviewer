using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <summary>The cases that need a second opinion and the answers that arrived.</summary>
/// <param name="Cases">Selected candidates.</param>
/// <param name="Record">Decisions of the alternate verifier, or null when none arrived or none was needed.</param>
/// <param name="Problem">Publishable reason why the opinions are missing.</param>
internal sealed record SecondOpinions(IReadOnlyList<CandidateFinding> Cases, VerificationRecord? Record, string? Problem)
{
    /// <summary>
    /// The independent verdict for a case, or null when it is missing. A case that the alternate verifier calls a
    /// duplicate takes the verdict of the case it kept, because the primary verifier decided on duplicates.
    /// </summary>
    public CandidateVerdict? Find(string candidateId)
    {
        if (Record is null)
        {
            return null;
        }

        Dictionary<string, CandidateVerdict> verdicts = Record.Verdicts
            .ToDictionary(verdict => verdict.CandidateId, StringComparer.OrdinalIgnoreCase);
        return verdicts.GetValueOrDefault(new DuplicateGroups(verdicts).GetRoot(candidateId));
    }
}

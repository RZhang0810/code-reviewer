using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <summary>
/// The saved results of all reviewers with final anonymous candidate IDs. The link from a candidate to its reviewer
/// stays here and in the database. It never reaches a verifier.
/// </summary>
internal sealed class ReviewerResults
{
    private readonly Dictionary<string, ReviewerRecord> _sources = new(StringComparer.Ordinal);

    public ReviewerResults(IReadOnlyList<ReviewerRecord> records)
    {
        Records = records;
        foreach (ReviewerRecord record in records)
        {
            foreach (CandidateFinding candidate in record.Candidates)
            {
                _sources[candidate.CandidateId] = record;
            }
        }

        Candidates = records
            .SelectMany(record => record.Candidates)
            .OrderBy(candidate => candidate.CandidateId.Length)
            .ThenBy(candidate => candidate.CandidateId, StringComparer.Ordinal)
            .ToList();
    }

    public IReadOnlyList<ReviewerRecord> Records { get; }

    /// <summary>All candidates in the order of their IDs.</summary>
    public IReadOnlyList<CandidateFinding> Candidates { get; }

    public IEnumerable<ReviewerRecord> Usable => Records.Where(IsUsable);

    public string GetAgentKey(string candidateId) => _sources[candidateId].Outcome.AgentKey;

    public string GetDisplayName(string candidateId) => _sources[candidateId].Outcome.DisplayName;

    /// <summary>The effort that the CLI confirmed, otherwise the requested one.</summary>
    public string? GetEffort(string candidateId)
    {
        ReviewerOutcome outcome = _sources[candidateId].Outcome;
        return outcome.Effective?.Effort ?? outcome.Requested?.Effort;
    }

    /// <summary>True when the reviewer returned at least one valid answer, even if it is incomplete.</summary>
    public static bool IsUsable(ReviewerRecord record) =>
        record.Outcome.Completed
        || record.Outcome.InspectedFiles.Count > 0
        || record.Outcome.SkippedFiles.Count > 0
        || record.Metadata != MetadataAssessment.NotVerified;
}

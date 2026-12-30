namespace CodeReviewer.Review;

/// <summary>Follows duplicate links to the candidate that was kept.</summary>
internal sealed class DuplicateGroups
{
    private readonly IReadOnlyDictionary<string, CandidateVerdict> _verdicts;
    private readonly ILookup<string, string> _members;

    /// <param name="verdicts">Verdicts by candidate ID whose duplicate links were already validated.</param>
    public DuplicateGroups(IReadOnlyDictionary<string, CandidateVerdict> verdicts)
    {
        _verdicts = verdicts;
        _members = verdicts.Keys.ToLookup(GetRoot, id => id, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Candidates that are not duplicates.</summary>
    public IEnumerable<string> Roots =>
        _verdicts.Values
            .Where(verdict => verdict.Disposition != FindingDisposition.Duplicate)
            .Select(verdict => verdict.CandidateId);

    /// <summary>The kept candidate and all of its duplicates.</summary>
    public IEnumerable<string> GetMembers(string root) => _members[root];

    public string GetRoot(string candidateId)
    {
        // Validated links have no cycle. The limit only keeps damaged stored data from looping forever.
        for (int step = 0; step <= _verdicts.Count; step++)
        {
            if (!_verdicts.TryGetValue(candidateId, out CandidateVerdict? verdict)
                || verdict.Disposition != FindingDisposition.Duplicate
                || verdict.DuplicateOf is null)
            {
                break;
            }

            candidateId = verdict.DuplicateOf;
        }

        return candidateId;
    }
}

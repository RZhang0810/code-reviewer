namespace CodeReviewer.Review;

/// <summary>Selects the candidates that the alternate verifier must assess independently.</summary>
internal sealed class SecondOpinionPolicy(
    ProjectSettings project,
    ReviewerResults reviewers,
    IReadOnlyDictionary<string, CandidateVerdict> verdicts)
{
    private readonly DuplicateGroups _groups = new(verdicts);
    private readonly Dictionary<string, CandidateFinding> _candidates =
        reviewers.Candidates.ToDictionary(candidate => candidate.CandidateId, StringComparer.Ordinal);

    /// <summary>
    /// Returns the kept candidate of each selected group, in ID order, with the most severe priority proposed for it.
    /// Neither the first decision nor the number of proposals is part of the result.
    /// </summary>
    public IReadOnlyList<CandidateFinding> Select()
    {
        List<CandidateFinding> selected = [];
        foreach (CandidateFinding candidate in reviewers.Candidates.Where(candidate => IsRoot(candidate.CandidateId)))
        {
            List<CandidateFinding> group = GetGroup(candidate.CandidateId);
            if (NeedsSecondOpinion(verdicts[candidate.CandidateId], group) || IsRejectedConsensus(candidate, selected))
            {
                selected.Add(candidate with { Priority = group.Min(member => member.Priority) });
            }
        }

        return selected;
    }

    private bool IsRoot(string candidateId) => verdicts[candidateId].Disposition != FindingDisposition.Duplicate;

    private List<CandidateFinding> GetGroup(string root) =>
        _groups.GetMembers(root).Select(id => _candidates[id]).ToList();

    private bool NeedsSecondOpinion(CandidateVerdict verdict, List<CandidateFinding> group)
    {
        bool confirmed = verdict.Disposition == FindingDisposition.Confirmed;
        bool verdictBlocks = BlockingPolicy.Blocks(project, verdict.Priority, _candidates[verdict.CandidateId].Category);
        List<bool> proposals = group.Select(member => BlockingPolicy.Blocks(project, member.Priority, member.Category)).ToList();

        bool severe = group.Any(member => member.Priority <= FindingPriority.P1)
            || (confirmed && verdict.Priority <= FindingPriority.P1);
        bool uncertainBlocker = verdict.Disposition == FindingDisposition.Uncertain
            && (verdictBlocks || proposals.Contains(true));
        bool severityDisputed = proposals.Distinct().Count() > 1
            || (confirmed && proposals.Exists(blocks => blocks != verdictBlocks));
        return severe || uncertainBlocker || severityDisputed;
    }

    /// <summary>True for the first rejected finding of a group of similar ones that every reviewer raised on its own.</summary>
    private bool IsRejectedConsensus(CandidateFinding candidate, List<CandidateFinding> selected)
    {
        if (!IsRejected(candidate)
            || selected.Exists(other => IsRejected(other) && CandidateSimilarity.AreSimilar(other, candidate)))
        {
            return false;
        }

        int contributors = reviewers.Candidates
            .Where(other => IsRejected(other) && CandidateSimilarity.AreSimilar(candidate, other))
            .Select(other => reviewers.GetAgentKey(other.CandidateId))
            .Distinct(StringComparer.Ordinal)
            .Count();
        return contributors > 1 && contributors == reviewers.Records.Count;
    }

    private bool IsRejected(CandidateFinding candidate) =>
        verdicts[candidate.CandidateId].Disposition == FindingDisposition.Rejected;
}

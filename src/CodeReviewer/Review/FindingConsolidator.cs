namespace CodeReviewer.Review;

/// <summary>Turns settled verdicts into findings with a stable identity, a blocking status and their contributors.</summary>
internal sealed class FindingConsolidator(
    ReviewContext context,
    ReviewerResults reviewers,
    VerificationResult verification,
    IReadOnlyList<Finding> existing)
{
    private readonly DuplicateGroups _groups = new(verification.Verdicts);
    private readonly Dictionary<string, CandidateFinding> _candidates =
        reviewers.Candidates.ToDictionary(candidate => candidate.CandidateId, StringComparer.Ordinal);

    private readonly Dictionary<string, Finding> _existing =
        existing.ToDictionary(finding => finding.IssueId, StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _usedIds = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Confirmed findings, the most severe first. Repeating the call after a restart gives the same IDs.</summary>
    public IReadOnlyList<Finding> CreateFindings() => GetRoots(FindingDisposition.Confirmed)
        .OrderBy(verdict => verdict.Priority)
        .ThenBy(verdict => _candidates[verdict.CandidateId].Location.Path, StringComparer.Ordinal)
        .ThenBy(verdict => _candidates[verdict.CandidateId].Location.StartLine ?? 0)
        .ThenBy(verdict => verdict.CandidateId, StringComparer.Ordinal)
        .Select(CreateFinding)
        .ToList();

    /// <summary>Open questions. They are shown as uncertain and never as confirmed defects.</summary>
    public IReadOnlyList<UncertainItem> CreateUncertainties() => GetRoots(FindingDisposition.Uncertain)
        .OrderBy(GetHighestPriority)
        .ThenBy(verdict => verdict.CandidateId, StringComparer.Ordinal)
        .Select(verdict => CreateUncertain(verdict, _candidates[verdict.CandidateId]))
        .ToList();

    private IEnumerable<CandidateVerdict> GetRoots(FindingDisposition disposition) =>
        _groups.Roots.Select(id => verification.Verdicts[id]).Where(verdict => verdict.Disposition == disposition);

    private UncertainItem CreateUncertain(CandidateVerdict verdict, CandidateFinding candidate)
    {
        FindingPriority priority = GetHighestPriority(verdict);
        bool blocks = BlockingPolicy.Blocks(context.Project.Settings, priority, candidate.Category);
        return new UncertainItem(
            candidate.Title,
            candidate.Location,
            priority,
            PriorIssueReference.RemoveFrom(verdict.Reason),
            verdict.Disputed || blocks);
    }

    /// <summary>The most severe priority that a reviewer or a verifier gave to the group.</summary>
    private FindingPriority GetHighestPriority(CandidateVerdict verdict)
    {
        FindingPriority proposed = _groups.GetMembers(verdict.CandidateId).Min(id => _candidates[id].Priority);
        return (FindingPriority)Math.Min((int)proposed, (int)verdict.Priority);
    }

    private Finding CreateFinding(CandidateVerdict verdict)
    {
        CandidateFinding candidate = _candidates[verdict.CandidateId];
        (string issueId, Finding? prior) = Identify(verdict, candidate);
        _usedIds.Add(issueId);
        ProjectSettings project = context.Project.Settings;
        return new Finding
        {
            IssueId = issueId,
            MergeRequest = context.MergeRequest,
            Priority = verdict.Priority,
            Blocking = BlockingPolicy.Blocks(project, verdict.Priority, candidate.Category),
            BlockingPolicyReason = BlockingPolicy.GetPolicyReason(project, verdict.Priority, candidate.Category),
            Category = candidate.Category,
            Location = candidate.Location,
            Symbol = candidate.Symbol,
            Title = candidate.Title,
            NormalizedRootCause = FindingIdentity.NormalizeRootCause(candidate.RootCause),
            RootCause = candidate.RootCause,
            Scenario = verdict.Scenario ?? candidate.Trigger,
            Expected = candidate.Expected,
            Actual = candidate.Actual,
            Impact = candidate.Impact,
            Evidence = DescribeEvidence(verdict, candidate),
            SuggestedFix = verdict.VerifiedFix ?? (verdict.FixAddressesCause ? candidate.SuggestedFix : null),
            Contributors = GetContributors(verdict.CandidateId),
            ContributorEfforts = GetContributorEfforts(verdict.CandidateId),
            VerifiedBy = DescribeVerifiers(verdict.CandidateId),
            Status = FindingStatus.Open,
            LastRecheckVerdict = prior?.LastRecheckVerdict,
            FirstJobId = prior?.FirstJobId ?? context.Job.Id,
            LastJobId = context.Job.Id,
            LastSeenHeadSha = context.Revision.HeadSha,
            DiscussionId = prior?.DiscussionId,
            NoteId = prior?.NoteId
        };
    }

    /// <summary>
    /// Keeps the ID of the matched earlier issue. Otherwise it derives a new one, and skips an ID that already belongs
    /// to a different issue. An equal ID with equal properties is the same issue, for example after a restart.
    /// </summary>
    private (string IssueId, Finding? Prior) Identify(CandidateVerdict verdict, CandidateFinding candidate)
    {
        string? reference = PriorIssueReference.Find(verdict);
        if (reference is not null
            && !_usedIds.Contains(reference)
            && _existing.TryGetValue(reference, out Finding? matched))
        {
            return (matched.IssueId, matched);
        }

        for (int attempt = 0; ; attempt++)
        {
            string id = FindingIdentity.CreateId(context.MergeRequest, candidate, attempt);
            if (_usedIds.Contains(id))
            {
                continue;
            }

            if (!_existing.TryGetValue(id, out Finding? same))
            {
                return (id, null);
            }

            if (FindingIdentity.IsSame(same, candidate))
            {
                return (id, same);
            }
        }
    }

    private static string DescribeEvidence(CandidateVerdict verdict, CandidateFinding candidate)
    {
        // A retry can already see the reopened status. Lead with the new evidence so a length limit cannot hide it.
        string reason = PriorIssueReference.RemoveFrom(verdict.Reason);
        return reason.StartsWith(VerdictReader.NewEvidencePrefix, StringComparison.Ordinal)
            ? $"{reason}\n\n{candidate.Evidence}"
            : candidate.Evidence;
    }

    /// <summary>Contributors are joined only here, after the verdicts are final.</summary>
    private List<string> GetContributors(string root) => _groups.GetMembers(root)
        .Select(reviewers.GetDisplayName)
        .Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal)
        .ToList();

    private Dictionary<string, string> GetContributorEfforts(string root)
    {
        Dictionary<string, string> efforts = new(StringComparer.Ordinal);
        foreach (string id in _groups.GetMembers(root))
        {
            if (reviewers.GetEffort(id) is { Length: > 0 } effort)
            {
                efforts[reviewers.GetDisplayName(id)] = effort;
            }
        }

        return efforts;
    }

    private string DescribeVerifiers(string candidateId)
    {
        string primary = verification.PrimaryName ?? string.Empty;
        return verification.ConfirmedTwice.Contains(candidateId) && verification.Outcome.AlternateVerifier is string alternate
            ? $"{primary} and {alternate}"
            : primary;
    }
}

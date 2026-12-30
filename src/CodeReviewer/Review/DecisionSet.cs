using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using CodeReviewer.Review.Wire;

namespace CodeReviewer.Review;

/// <summary>Collects the decisions of one verifier and checks that every candidate has exactly one valid decision.</summary>
internal sealed class DecisionSet(ReviewContext context, IReadOnlyList<CandidateFinding> candidates, VerdictReader reader)
{
    private readonly Dictionary<string, CandidateFinding> _candidates =
        candidates.ToDictionary(candidate => candidate.CandidateId, StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, CandidateVerdict> _verdicts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _problems = new(StringComparer.OrdinalIgnoreCase);

    private bool _hasValidResponse;

    /// <summary>True when the verifier decided something. Otherwise another verifier should do the work.</summary>
    public bool IsUsable => _hasValidResponse && (candidates.Count == 0 || _verdicts.Count > 0);

    public MetadataAssessment Metadata { get; private set; } = MetadataAssessment.NotVerified;
    public string? MetadataProblem { get; private set; } = "`metadata` is missing.";

    /// <summary>Valid decisions in the order of the candidates.</summary>
    public IReadOnlyList<CandidateVerdict> Verdicts => candidates
        .Where(candidate => _verdicts.ContainsKey(candidate.CandidateId))
        .Select(candidate => _verdicts[candidate.CandidateId])
        .ToList();

    public IReadOnlyList<CandidateFinding> Undecided =>
        candidates.Where(candidate => !_verdicts.ContainsKey(candidate.CandidateId)).ToList();

    /// <summary>Reads the decisions for the requested candidates only. Decisions for other IDs are ignored.</summary>
    public void Apply(string? json, IReadOnlyList<CandidateFinding> requested)
    {
        HashSet<string> open = requested.Select(candidate => candidate.CandidateId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!TryReadResponse(json, out VerifierResponse? response, out string problem))
        {
            RecordForAll(open, problem);
            return;
        }

        _hasValidResponse = true;
        ReadMetadata(response.Metadata);
        ILookup<string, JsonElement> decisions = response.Decisions.ToLookup(
            element => WireJson.PeekText(element, "candidateId")?.Trim() ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);
        foreach (string id in open)
        {
            ReadDecision(id, decisions[id].ToList());
        }
    }

    public void RecordForAll(IEnumerable<string> candidateIds, string problem)
    {
        foreach (string id in candidateIds)
        {
            _problems[id] = problem;
        }

        if (!_hasValidResponse)
        {
            MetadataProblem = $"The whole answer was refused. {problem}";
        }
    }

    /// <summary>
    /// Checks all duplicate links together. A decision with an invalid target is removed, so its candidate is undecided.
    /// </summary>
    public void CheckDuplicateTargets()
    {
        foreach (CandidateVerdict verdict in Verdicts.Where(verdict => verdict.Disposition == FindingDisposition.Duplicate))
        {
            string? problem = FindTargetProblem(verdict);
            if (problem is null)
            {
                // Later stages compare IDs exactly, so keep the spelling of the candidate and not the verifier's.
                CandidateFinding target = _candidates[verdict.DuplicateOf!];
                _verdicts[verdict.CandidateId] = verdict with { DuplicateOf = target.CandidateId };
                continue;
            }

            _problems[verdict.CandidateId] = problem;
            _verdicts.Remove(verdict.CandidateId);
        }
    }

    public IReadOnlyList<string> DescribeProblems() => Undecided
        .Select(candidate => candidate.CandidateId)
        .Select(id => $"{id}: {_problems.GetValueOrDefault(id, "There is no decision.")}")
        .ToList();

    private bool TryReadResponse(string? json, [NotNullWhen(true)] out VerifierResponse? response, out string problem)
    {
        if (!WireJson.TryRead(json ?? string.Empty, out response, out problem))
        {
            return false;
        }

        if (response.SchemaVersion != WireJson.SchemaVersion)
        {
            problem = $"`schemaVersion` must be {WireJson.SchemaVersion}.";
        }
        else if (!string.Equals(response.Revision.Trim(), context.Revision.HeadSha, StringComparison.OrdinalIgnoreCase))
        {
            problem = "`revision` is not the full pinned head commit of this request.";
        }

        return problem.Length == 0;
    }

    private void ReadDecision(string id, List<JsonElement> decisions)
    {
        if (decisions.Count != 1)
        {
            _problems[id] = decisions.Count == 0 ? "There is no decision." : "There is more than one decision.";
            return;
        }

        CandidateVerdict? verdict = reader.Read(decisions[0], _candidates[id], out string problem);
        if (verdict is null)
        {
            _problems[id] = problem;
            return;
        }

        _verdicts[id] = verdict;
        _problems.Remove(id);
    }

    private string? FindTargetProblem(CandidateVerdict verdict)
    {
        HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase) { verdict.CandidateId };
        string? target = verdict.DuplicateOf;
        while (target is not null)
        {
            if (!_candidates.ContainsKey(target))
            {
                return $"The duplicate target \"{context.Text.Summarize(target, 40)}\" is not a candidate of this request.";
            }

            if (!visited.Add(target))
            {
                return "The duplicate links form a circle. Decide one of the candidates on its own.";
            }

            CandidateVerdict? next = _verdicts.GetValueOrDefault(target);
            if (next?.Disposition == FindingDisposition.Rejected)
            {
                return $"The duplicate target {target} was rejected. Decide this candidate on its own.";
            }

            target = next?.Disposition == FindingDisposition.Duplicate ? next.DuplicateOf : null;
        }

        return null;
    }

    private void ReadMetadata(WireMetadata metadata)
    {
        FieldReader fields = new(context.Text);
        MetadataAssessment? assessment = MetadataReader.Read(metadata, fields, allowUndecided: true);
        if (assessment is not null)
        {
            // Every batch repeats this assessment. Keep a decided answer together with its evidence and proposal.
            if ((assessment.TitleAccurate is not null || Metadata.TitleAccurate is null)
                && (assessment.DescriptionAccurate is not null || Metadata.DescriptionAccurate is null))
            {
                Metadata = assessment;
            }

            MetadataProblem = null;
        }
        else if (Metadata == MetadataAssessment.NotVerified)
        {
            MetadataProblem = $"`metadata` was refused. {fields.Problem}";
        }
    }
}

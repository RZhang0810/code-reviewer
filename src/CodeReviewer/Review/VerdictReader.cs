using System.Text.Json;
using CodeReviewer.Review.Wire;

namespace CodeReviewer.Review;

/// <summary>Validates one verifier's decisions and applies the earlier issue policy after duplicate links are checked.</summary>
internal sealed class VerdictReader(ModelTextCleaner text, PriorIssueMatcher priorIssues)
{
    public const string NewEvidencePrefix = "New evidence since the dismissal: ";

    private readonly Dictionary<string, (Finding Issue, string? NewEvidence)> _links = new(StringComparer.Ordinal);

    /// <summary>Returns the verdict, or null with the exact problem. Duplicate targets are checked later as a whole.</summary>
    public CandidateVerdict? Read(JsonElement element, CandidateFinding candidate, out string problem)
    {
        if (!WireJson.TryRead(element, out WireDecision? decision, out problem))
        {
            return null;
        }

        FieldReader fields = new(text);
        if (!WireJson.TryReadName(decision.Disposition, out FindingDisposition disposition))
        {
            fields.Fail($"`disposition` must be one of: {string.Join(", ", Enum.GetNames<FindingDisposition>())}.");
        }

        if (!WireJson.TryReadName(decision.Priority, out FindingPriority priority))
        {
            fields.Fail("`priority` must be P0, P1, P2 or P3.");
        }

        CandidateVerdict verdict = new()
        {
            CandidateId = candidate.CandidateId,
            Disposition = disposition,
            Priority = priority,
            Reason = PriorIssueReference.RemoveFrom(fields.Required("reason", decision.Reason)),
            DuplicateOf = disposition == FindingDisposition.Duplicate ? ReadTarget(decision, fields) : null,
            Scenario = disposition == FindingDisposition.Confirmed
                ? fields.Required("scenario", decision.Scenario)
                : fields.Optional("scenario", decision.Scenario),
            VerifiedFix = fields.Optional("verifiedFix", decision.VerifiedFix),
            FixAddressesCause = decision.FixAddressesCause && candidate.SuggestedFix is not null
        };
        string? newEvidence = fields.Optional("materialNewEvidence", decision.MaterialNewEvidence);

        problem = fields.Problem;
        if (!fields.IsValid)
        {
            return null;
        }

        // A correction can replace a duplicate whose target was invalid.
        _links.Remove(candidate.CandidateId);
        if (priorIssues.Resolve(candidate, decision.PriorIssueId) is Finding issue)
        {
            _links[candidate.CandidateId] = (issue, newEvidence);
        }

        return disposition == FindingDisposition.Confirmed && !decision.IntroducedOrWorsened
            ? verdict with { Disposition = FindingDisposition.PreExisting }
            : verdict;
    }

    /// <summary>Links validated groups before saving the verdicts, while the original dismissal status is still known.</summary>
    public IReadOnlyList<CandidateVerdict> LinkEarlierIssues(IReadOnlyList<CandidateVerdict> verdicts)
    {
        DuplicateGroups groups = new(verdicts.ToDictionary(verdict => verdict.CandidateId, StringComparer.Ordinal));
        return verdicts.Select(verdict => ApplyPolicy(verdict, groups)).ToList();
    }

    private static string? ReadTarget(WireDecision decision, FieldReader fields)
    {
        string target = decision.DuplicateOf?.Trim() ?? string.Empty;
        if (target.Length == 0)
        {
            fields.Fail("`duplicateOf` is required for a duplicate.");
        }

        return target;
    }

    private CandidateVerdict ApplyPolicy(CandidateVerdict verdict, DuplicateGroups groups)
    {
        if (!_links.TryGetValue(verdict.CandidateId, out var link))
        {
            if (verdict.Disposition != FindingDisposition.Confirmed
                || groups.GetMembers(verdict.CandidateId).FirstOrDefault(_links.ContainsKey) is not string member)
            {
                return verdict;
            }

            link = _links[member];
        }

        if (verdict.Disposition is FindingDisposition.Confirmed or FindingDisposition.Duplicate
            && link.NewEvidence is not null)
        {
            verdict = verdict with { Reason = $"{NewEvidencePrefix}{link.NewEvidence}\n\n{verdict.Reason}" };
        }
        else if (verdict.Disposition == FindingDisposition.Confirmed && link.Issue.Status == FindingStatus.Dismissed)
        {
            verdict = verdict with
            {
                Disposition = FindingDisposition.OutOfScope,
                Reason = $"A person dismissed this issue earlier, and no new evidence changes that decision. {verdict.Reason}"
            };
        }

        return PriorIssueReference.Attach(verdict, link.Issue);
    }
}

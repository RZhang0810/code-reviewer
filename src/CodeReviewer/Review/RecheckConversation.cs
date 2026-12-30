using System.Text.Json;
using CodeReviewer.Models;
using CodeReviewer.Persistence;
using CodeReviewer.Review.Wire;

namespace CodeReviewer.Review;

/// <summary>Has one verifier recheck a list of issues, with at most one correction.</summary>
internal sealed class RecheckConversation(
    AgentTurns turns,
    ReviewContext context,
    AgentAssignment verifier,
    IReadOnlyList<Finding> issues)
{
    private readonly RecheckPrompts _prompts = new(context);
    private readonly Dictionary<string, RecheckResult> _results = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _problems = new(StringComparer.OrdinalIgnoreCase);
    private AgentTurnResult? _lastResult;

    public AgentTurnStatus LastStatus => _lastResult?.Status ?? AgentTurnStatus.Failed;

    private List<Finding> Undecided => issues.Where(issue => !_results.ContainsKey(issue.IssueId)).ToList();

    /// <summary>Returns the valid results, which may not cover every issue, or null when there are none.</summary>
    public async Task<VerificationRecord?> RunAsync(bool isAlternate, CancellationToken cancellationToken)
    {
        bool answered = await SendAsync(_prompts.CreateInitial(issues), isAlternate, cancellationToken);
        if (answered && Undecided.Count > 0)
        {
            await SendAsync(_prompts.CreateCorrection(DescribeProblems(), Undecided), isAlternate, cancellationToken);
        }

        return _results.Count == 0
            ? null
            : new VerificationRecord(
                verifier.Agent,
                isAlternate,
                [],
                issues.Where(issue => _results.ContainsKey(issue.IssueId)).Select(issue => _results[issue.IssueId]).ToList(),
                MetadataAssessment.NotVerified,
                _lastResult!.Requested,
                _lastResult.Effective);
    }

    /// <summary>
    /// Record an unanswered batch so a retry cannot contradict a verdict already published.
    /// </summary>
    public VerificationRecord CreateUnanswered(bool isAlternate) => new(
        verifier.Agent,
        isAlternate,
        [],
        [],
        MetadataAssessment.NotVerified,
        _lastResult?.Requested ?? new AgentSettingsReport(null, null, null, null),
        _lastResult?.Effective);

    /// <summary>Returns false when the conversation cannot continue.</summary>
    private async Task<bool> SendAsync(string prompt, bool isAlternate, CancellationToken cancellationToken)
    {
        AgentTurnResult result = await turns.RunAsync(
            context,
            verifier,
            AgentRole.Verifier,
            prompt,
            ReviewSchemas.Recheck,
            cancellationToken,
            isSecondOpinion: isAlternate);
        _lastResult = result;
        if (result.Succeeded)
        {
            Apply(result.Json);
            return true;
        }

        RecordForAll("The final answer was missing or was not one JSON object.");
        return result.Status == AgentTurnStatus.InvalidOutput;
    }

    private void Apply(string? json)
    {
        if (!WireJson.TryRead(json ?? string.Empty, out RecheckResponse? response, out string problem))
        {
            RecordForAll(problem);
            return;
        }

        if (response.SchemaVersion != WireJson.SchemaVersion
            || !string.Equals(response.Revision.Trim(), context.Revision.HeadSha, StringComparison.OrdinalIgnoreCase))
        {
            RecordForAll("`schemaVersion` or `revision` does not belong to this request.");
            return;
        }

        ILookup<string, JsonElement> results = response.Results.ToLookup(
            element => WireJson.PeekText(element, "issueId")?.Trim() ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);
        foreach (Finding issue in Undecided)
        {
            ReadResult(issue, results[issue.IssueId].ToList());
        }
    }

    private void ReadResult(Finding issue, List<JsonElement> elements)
    {
        if (elements.Count != 1)
        {
            _problems[issue.IssueId] = elements.Count == 0 ? "There is no result." : "There is more than one result.";
            return;
        }

        if (!WireJson.TryRead(elements[0], out WireRecheckResult? wire, out string problem))
        {
            _problems[issue.IssueId] = problem;
            return;
        }

        FieldReader fields = new(context.Text);
        if (!WireJson.TryReadName(wire.Verdict, out RecheckVerdict verdict))
        {
            fields.Fail($"`verdict` must be one of: {string.Join(", ", Enum.GetNames<RecheckVerdict>())}.");
        }

        string evidence = fields.Required("evidence", wire.Evidence);
        string? newEvidence = fields.Optional("materialNewEvidence", wire.MaterialNewEvidence);
        if (issue.Status == FindingStatus.Dismissed && verdict == RecheckVerdict.StillPresent)
        {
            if (newEvidence is null)
            {
                verdict = RecheckVerdict.IntentionallyDismissed;
                evidence = $"The earlier dismissal stands because no material new evidence was supplied. {evidence}";
            }
            else
            {
                evidence = $"{VerdictReader.NewEvidencePrefix}{newEvidence}\n\n{evidence}";
            }
        }

        if (fields.IsValid)
        {
            _results[issue.IssueId] = new RecheckResult(issue.IssueId, verdict, evidence);
        }
        else
        {
            _problems[issue.IssueId] = fields.Problem;
        }
    }

    private void RecordForAll(string problem)
    {
        foreach (Finding issue in Undecided)
        {
            _problems[issue.IssueId] = problem;
        }
    }

    private List<string> DescribeProblems() => Undecided
        .Select(issue => $"{issue.IssueId}: {_problems.GetValueOrDefault(issue.IssueId, "There is no result.")}")
        .ToList();
}

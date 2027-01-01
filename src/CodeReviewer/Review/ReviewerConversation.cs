using CodeReviewer.Models;
using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <summary>Runs one reviewer: the review, at most one correction, and bounded follow-up batches in the same session.</summary>
internal sealed class ReviewerConversation(
    AgentTurns turns,
    ReviewContext context,
    AgentAssignment assignment,
    DiagnosticsReport? diagnostics,
    int maxContinuations)
{
    private readonly ReviewerPrompts _prompts = new(context, diagnostics);
    private readonly ReviewerAssessment _assessment = new(context);
    private bool _correctionUsed;
    private int _continuations;
    private int _turns;
    private TimeSpan _duration;
    private AgentTurnResult? _lastResult;

    public async Task<ReviewerRun> RunAsync(CancellationToken cancellationToken)
    {
        string? prompt = _prompts.CreateInitial();
        while (prompt is not null)
        {
            AgentTurnResult result = await turns.RunAsync(
                context,
                assignment,
                AgentRole.Reviewer,
                prompt,
                ReviewSchemas.Reviewer,
                cancellationToken);
            _lastResult = result;
            _turns++;
            _duration += result.Duration;
            prompt = Apply(result) ? SelectNextPrompt() : null;
        }

        return CreateRun();
    }

    /// <summary>Returns false when the conversation cannot continue.</summary>
    private bool Apply(AgentTurnResult result)
    {
        switch (result.Status)
        {
            case AgentTurnStatus.Succeeded:
                _assessment.Apply(result.Json);
                return true;
            case AgentTurnStatus.InvalidOutput:
                _assessment.RejectResponse("The final answer was missing or was not one JSON object.");
                return true;
            default:
                return false;
        }
    }

    private string? SelectNextPrompt()
    {
        if (!_correctionUsed && _assessment.FindProblems().Count > 0)
        {
            _correctionUsed = true;
            return _prompts.CreateCorrection(_assessment);
        }

        if (_assessment.LastResponseRejected || !_assessment.MoreFindingsRemain || _continuations >= maxContinuations)
        {
            return null;
        }

        _continuations++;
        return _prompts.CreateContinuation(_assessment, _continuations, maxContinuations);
    }

    private ReviewerRun CreateRun()
    {
        List<string> reasons = DescribeFailure();
        ReviewerOutcome outcome = new()
        {
            AgentKey = assignment.Agent,
            DisplayName = turns.GetDisplayName(assignment.Agent),
            Completed = reasons.Count == 0,
            FailureReason = reasons.Count == 0 ? null : string.Join("; ", reasons),
            InspectedFiles = _assessment.InspectedFiles,
            SkippedFiles = _assessment.HasUsableResponse ? _assessment.SkippedFiles : [],
            Limitations = _assessment.Limitations,
            CandidateCount = _assessment.Accepted.Count,
            TruncatedFindings = _assessment.MoreFindingsRemain,
            Requested = _lastResult?.Requested,
            Effective = _lastResult?.Effective,
            Duration = _duration
        };
        ReviewerRecord record = new(outcome, _assessment.Accepted, _assessment.Metadata);
        return new ReviewerRun(
            record,
            _lastResult is null || AgentTurns.MayRecover(_lastResult.Status),
            _turns,
            _assessment.PreExistingCount);
    }

    private List<string> DescribeFailure()
    {
        List<string> reasons = [];
        bool stopped = _lastResult is { Status: not (AgentTurnStatus.Succeeded or AgentTurnStatus.InvalidOutput) };
        if (stopped)
        {
            reasons.Add(AgentTurns.Describe(_lastResult!.Status));
        }

        reasons.AddRange(_assessment.DescribeGaps());
        if (_assessment.MoreFindingsRemain)
        {
            reasons.Add("it has more findings than it could report in the allowed batches");
        }

        if (reasons.Count == 0 && !_assessment.HasUsableResponse)
        {
            reasons.Add("it returned no usable assessment");
        }

        return reasons;
    }
}

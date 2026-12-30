using CodeReviewer.Models;
using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <summary>Runs one verifier: all candidate batches in the same session, then at most one correction.</summary>
internal sealed class VerifierConversation(
    AgentTurns turns,
    ReviewContext context,
    AgentAssignment verifier,
    DecisionSet decisions)
{
    private AgentTurnResult? _lastResult;

    /// <summary>The status of the last turn, for the reason when the conversation gave nothing usable.</summary>
    public AgentTurnStatus LastStatus => _lastResult?.Status ?? AgentTurnStatus.Failed;

    /// <summary>
    /// Returns the valid decisions, which may not cover every candidate. Returns null when a turn failed before all
    /// batches were answered, so that another verifier decides everything and duplicate links stay consistent.
    /// </summary>
    public async Task<VerificationRecord?> RunAsync(
        IReadOnlyList<IReadOnlyList<CandidateFinding>> batches,
        VerifierPrompts prompts,
        bool isAlternate,
        CancellationToken cancellationToken)
    {
        for (int index = 0; index < batches.Count; index++)
        {
            string prompt = index == 0
                ? prompts.CreateInitial(batches[index])
                : prompts.CreateBatch(batches[index], index + 1);
            if (!await SendAsync(prompt, batches[index], isAlternate, cancellationToken))
            {
                return null;
            }
        }

        decisions.CheckDuplicateTargets();
        if (decisions.Undecided.Count > 0 || (!isAlternate && decisions.MetadataProblem is not null))
        {
            await SendAsync(prompts.CreateCorrection(decisions), decisions.Undecided, isAlternate, cancellationToken);
            decisions.CheckDuplicateTargets();
        }

        return decisions.IsUsable ? CreateRecord(isAlternate) : null;
    }

    /// <summary>
    /// A record without any answer. It marks a second opinion as failed, so a retry of the publication cannot ask again and
    /// contradict what was already published.
    /// </summary>
    public VerificationRecord CreateUnanswered() => new(
        verifier.Agent,
        IsAlternate: true,
        [],
        [],
        MetadataAssessment.NotVerified,
        _lastResult?.Requested ?? new AgentSettingsReport(null, null, null, null),
        _lastResult?.Effective);

    private async Task<bool> SendAsync(
        string prompt,
        IReadOnlyList<CandidateFinding> requested,
        bool isAlternate,
        CancellationToken cancellationToken)
    {
        AgentTurnResult result = await turns.RunAsync(
            context,
            verifier,
            AgentRole.Verifier,
            prompt,
            ReviewSchemas.Verifier,
            cancellationToken,
            isSecondOpinion: isAlternate);
        _lastResult = result;
        if (result.Status == AgentTurnStatus.InvalidOutput)
        {
            decisions.RecordForAll(
                requested.Select(candidate => candidate.CandidateId),
                "The final answer was missing or was not one JSON object.");
            return true;
        }

        if (result.Succeeded)
        {
            decisions.Apply(result.Json, requested);
        }

        return result.Succeeded;
    }

    private VerificationRecord CreateRecord(bool isAlternate) => new(
        verifier.Agent,
        isAlternate,
        decisions.Verdicts,
        [],
        isAlternate ? MetadataAssessment.NotVerified : decisions.Metadata,
        _lastResult!.Requested,
        _lastResult.Effective);
}

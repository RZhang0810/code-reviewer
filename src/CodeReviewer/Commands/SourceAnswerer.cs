using CodeReviewer.Checkout;
using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Models;
using CodeReviewer.Persistence;
using CodeReviewer.Review;
using CodeReviewer.Secrets;

namespace CodeReviewer.Commands;

/// <summary>
/// Lets one reviewer read the pinned source to answer a question. It uses the reviewer's own session and shares the
/// checkout, but it does not take the review slot.
/// </summary>
internal sealed class SourceAnswerer(
    ReviewerSettings settings,
    IAgentRunner agents,
    ICheckoutManager checkouts,
    IRevisionReader revisions,
    ITrackingStore tracking,
    ISecretRedactor redactor,
    TimeProvider time,
    ILogger<SourceAnswerer> logger)
{
    private const string NoCheckout = "I need the source code to answer this, but I could not prepare it.";
    private const string NoReviewer = "I need the source code to answer this, but no reviewer could finish the inspection.";
    private const string Changed =
        "I need the source code to answer this, but the checkout did not match the commit exactly, so I did not use it.";

    public async Task<SourceAnswer> AnswerAsync(
        CommandContext context,
        QuestionEvidence evidence,
        CancellationToken cancellationToken)
    {
        ICheckoutLease? lease = await TryAcquireAsync(context, cancellationToken);
        if (lease is null)
        {
            return SourceAnswer.Failed(NoCheckout);
        }

        await using (lease)
        {
            return await InspectAsync(context, evidence, lease, cancellationToken);
        }
    }

    private async Task<ICheckoutLease?> TryAcquireAsync(CommandContext context, CancellationToken cancellationToken)
    {
        try
        {
            return await checkouts.TryAcquireCurrentAsync(context.Key, cancellationToken)
                ?? await CreateCheckoutAsync(context, cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or GitLabException))
        {
            // Trying the whole command again would repeat the model call and most likely fail the same way.
            logger.LogError(
                "{MergeRequest}: the source for a question could not be prepared: {Problem}",
                context.Key,
                redactor.Summarize(exception.Message));
            return null;
        }
    }

    private async Task<ICheckoutLease?> CreateCheckoutAsync(CommandContext context, CancellationToken cancellationToken)
    {
        (GitLabMergeRequest mergeRequest, RevisionIdentity? revision) =
            await revisions.ReadAsync(context.Project, context.Key.Iid, cancellationToken);
        if (revision is null || !mergeRequest.IsOpen)
        {
            logger.LogWarning(
                "{MergeRequest}: a question has no checkout. The merge request is closed or its diff is not ready.",
                context.Key);
            return null;
        }

        // Only a tracked merge request gets its checkout removed after it closes.
        await tracking.TrackAsync(context.Key, cancellationToken);
        ICheckoutLease lease = await checkouts.AcquireAsync(context.Project, context.Key, revision, cancellationToken);
        try
        {
            await tracking.SetCheckoutAsync(context.Key, present: true, problem: null, cancellationToken);
            return lease;
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
    }

    private async Task<SourceAnswer> InspectAsync(
        CommandContext context,
        QuestionEvidence evidence,
        ICheckoutLease lease,
        CancellationToken cancellationToken)
    {
        if (!await IsUnchangedAsync(lease, "before", cancellationToken))
        {
            return SourceAnswer.Failed(Changed);
        }

        string prompt = evidence.AddTo(new CommandPrompt(redactor))
            .AddFact("sourceDirectory", lease.Layout.SourceDirectory)
            .AddFact("headSha", lease.Revision.HeadSha)
            .AddFact("baseSha", lease.Revision.BaseSha)
            .Render("answer-source.md");
        TimeSpan timeout = TimeSpan.FromMinutes(settings.Limits.GeneralTurnMinutes);

        // The same session may be busy with an in-depth review before the question's own turn starts.
        int waitMinutes = Math.Max(settings.Limits.GeneralTurnMinutes, settings.Limits.InDepthTurnMinutes);
        DateTimeOffset deadline = time.GetUtcNow().AddMinutes(waitMinutes) + timeout;
        foreach (AgentAssignment reviewer in settings.Models.Reviewers)
        {
            AgentTurnRequest request = new()
            {
                MergeRequest = context.Key,
                AgentKey = reviewer.Agent,
                Role = AgentRole.Reviewer,
                Effort = reviewer.GeneralEffort,
                Prompt = prompt,
                JsonSchema = PromptLibrary.Read("Schemas.answer.json"),
                Timeout = timeout,
                Deadline = deadline
            };
            AgentTurnResult result = await agents.RunAsync(request, cancellationToken);
            if (!await IsUnchangedAsync(lease, $"after {reviewer.Agent} answered", cancellationToken))
            {
                return SourceAnswer.Failed(Changed);
            }

            if (result.Succeeded
                && DispatcherClient.TryRead(result.Json, ModelAnswer.ReadFromSource) is ModelAnswer answer)
            {
                return new SourceAnswer(answer, lease.Revision, null);
            }

            LogFailure(context.Key, reviewer.Agent, result);
            if (!IsReviewerUnavailable(result.Status))
            {
                break;
            }
        }

        return SourceAnswer.Failed(NoReviewer);
    }

    /// <summary>
    /// Exactly one reviewer answers. The next one is asked only when this one could not work at all, not when it
    /// worked and gave no usable answer.
    /// </summary>
    private static bool IsReviewerUnavailable(AgentTurnStatus status) => status
        is AgentTurnStatus.Unavailable or AgentTurnStatus.ProviderFailure or AgentTurnStatus.SessionFailure;

    private async Task<bool> IsUnchangedAsync(ICheckoutLease lease, string moment, CancellationToken cancellationToken)
    {
        string? changes;
        try
        {
            changes = await checkouts.FindChangesAsync(lease, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // A checkout that cannot be verified counts as changed.
            changes = $"The check failed: {exception.Message}";
        }

        if (changes is null)
        {
            return true;
        }

        logger.LogError(
            "{MergeRequest}: the checkout differed from its pinned commit {Moment}: {Changes}",
            lease.MergeRequest,
            moment,
            redactor.Summarize(changes));
        return false;
    }

    private void LogFailure(MergeRequestKey mergeRequest, string agent, AgentTurnResult result) =>
        logger.LogWarning(
            "{MergeRequest}: reviewer {Agent} did not answer the question ({Status}): {Problem}",
            mergeRequest,
            agent,
            result.Status,
            redactor.Summarize(result.Problem ?? "The answer does not follow the contract."));
}

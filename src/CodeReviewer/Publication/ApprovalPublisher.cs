using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;
using CodeReviewer.Review;

namespace CodeReviewer.Publication;

/// <summary>
/// Runs under the summary's MR lock after publication. A durable intent precedes each single GitLab write.
/// The next refresh reconciles a lost response against the complete list of approvers by numeric user ID.
/// </summary>
internal sealed class ApprovalPublisher(
    IGitLabClientFactory clients,
    IRevisionReader revisions,
    IJobStore jobs,
    ApprovalStore store,
    TimeProvider time,
    ILogger<ApprovalPublisher> logger)
{
    public const string ApprovedStatus = "✅ Approved";

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);

    public async Task<(string Status, bool Changed)> ReconcileAsync(
        ProjectContext project,
        MergeRequestKey key,
        MergeRequestFacts facts,
        ApprovalDecision decision,
        CancellationToken cancellationToken)
    {
        if (!project.Settings.AutoApprove || !facts.Snapshot.IsOpen)
        {
            return (facts.Snapshot.IsOpen ? "Automatic approval disabled" : "Review ended", false);
        }

        if (facts.ApprovedByBot is not bool approved)
        {
            return ("Approval status unavailable", false);
        }

        long botId = project.Bot.UserId;
        ApprovalRecord? saved = await store.GetAsync(key, botId, cancellationToken);
        if (approved)
        {
            return await ReconcileExistingAsync(project, key, facts, decision, saved, cancellationToken);
        }

        if (saved is { State: ApprovalState.Approved or ApprovalState.Withdrawing or ApprovalState.WithdrawalFailed })
        {
            // Respect an external reset. Do not restore the approval from the same review on each poll.
            saved = saved with { State = ApprovalState.Withdrawn };
            await store.SaveAsync(key, botId, saved, cancellationToken);
        }

        if (decision.Hold is not null || decision.JobId is not Guid jobId || facts.Snapshot.Revision is not { } revision)
        {
            return (decision.Hold ?? "Approval withheld", false);
        }

        if (saved?.JobId == jobId)
        {
            if (saved.State == ApprovalState.ApprovalFailed)
            {
                return ($"Approval failed ({saved.Failure})", false);
            }

            if (saved.State == ApprovalState.Withdrawn)
            {
                return ("Approval withdrawn", false);
            }

            if (time.GetUtcNow() - saved.AttemptedAt < RetryDelay)
            {
                return ("Approval pending", false);
            }
        }

        // A final summary can be visible for a moment while its job still holds the lease.
        if (await jobs.GetActiveAsync(key, cancellationToken) is not null
            || await jobs.GetAsync(jobId, cancellationToken) is not { State: JobState.Completed })
        {
            return ("Approval pending", false);
        }

        (GitLabMergeRequest mr, RevisionIdentity? latest) = await revisions.ReadAsync(project, key.Iid, cancellationToken);
        if (latest != revision || !mr.IsOpen || mr.Draft || mr.HasConflicts != false
            || mr.DetailedMergeStatus is not (MergeStatusRules.Mergeable or "not_approved")
            || mr.HeadPipeline?.Id != facts.MergeRequest.HeadPipeline?.Id
            || mr.HeadPipeline?.Status != facts.MergeRequest.HeadPipeline?.Status
            || (facts.Snapshot.DiscussionsMustBeResolved && mr.BlockingDiscussionsResolved == false))
        {
            return ("Merge checks changed", false);
        }

        ApprovalRecord intent = new(jobId, revision, ApprovalState.Approving, time.GetUtcNow());
        return await WriteAsync(project, key, intent, cancellationToken);
    }

    private async Task<(string Status, bool Changed)> ReconcileExistingAsync(
        ProjectContext project,
        MergeRequestKey key,
        MergeRequestFacts facts,
        ApprovalDecision decision,
        ApprovalRecord? saved,
        CancellationToken cancellationToken)
    {
        if (saved is null || saved.State is ApprovalState.Withdrawn or ApprovalState.ApprovalFailed)
        {
            // A bot account can be used outside the reviewer. Never adopt an existing approval.
            return ("Existing bot approval", false);
        }

        bool changed = facts.Snapshot.Revision is { } current
            ? current != saved.Revision
            : facts.MergeRequest.Sha is { } head && head != saved.Revision.HeadSha
                || facts.MergeRequest.TargetBranch != saved.Revision.TargetBranch;
        if (!changed && !decision.Invalidated)
        {
            if (saved.State != ApprovalState.Approved)
            {
                await store.SaveAsync(key, project.Bot.UserId, saved with { State = ApprovalState.Approved }, cancellationToken);
            }

            return (facts.Snapshot.Revision is null ? "Revision unavailable" : ApprovedStatus, false);
        }

        if (saved.State == ApprovalState.WithdrawalFailed)
        {
            return ($"Withdrawal failed ({saved.Failure})", false);
        }

        DateTimeOffset now = time.GetUtcNow();
        if (saved.State == ApprovalState.Withdrawing && now - saved.AttemptedAt < RetryDelay)
        {
            return ("Withdrawal pending", false);
        }

        ApprovalRecord intent = saved with { State = ApprovalState.Withdrawing, AttemptedAt = now };
        return await WriteAsync(project, key, intent, cancellationToken);
    }

    private async Task<(string Status, bool Changed)> WriteAsync(
        ProjectContext project,
        MergeRequestKey key,
        ApprovalRecord intent,
        CancellationToken cancellationToken)
    {
        IGitLabClient client = clients.Create(project);
        bool approve = intent.State == ApprovalState.Approving;
        await store.SaveAsync(key, project.Bot.UserId, intent, cancellationToken);
        try
        {
            if (approve)
            {
                await client.ApproveAsync(key.Iid, intent.Revision.HeadSha, cancellationToken);
            }
            else
            {
                await client.UnapproveAsync(key.Iid, cancellationToken);
            }
        }
        catch (GitLabException exception)
        {
            logger.LogWarning("{Project} !{Iid}: {Action} failed: {Problem}",
                project.Alias, key.Iid, intent.State, exception.Message);
            string action = approve ? "Approval" : "Withdrawal";
            if (exception.IsTransient)
            {
                return ($"{action} pending", false);
            }

            ApprovalRecord failed = intent with
            {
                State = approve ? ApprovalState.ApprovalFailed : ApprovalState.WithdrawalFailed,
                Failure = exception.Failure.ToString()
            };
            await store.SaveAsync(key, project.Bot.UserId, failed, cancellationToken);
            return ($"{action} failed ({failed.Failure})", exception.Failure == GitLabFailure.Conflict);
        }

        ApprovalRecord applied = intent with { State = approve ? ApprovalState.Approved : ApprovalState.Withdrawn };
        await store.SaveAsync(key, project.Bot.UserId, applied, cancellationToken);
        logger.LogInformation("{Project} !{Iid}: bot approval {State} for {Commit}.",
            project.Alias, key.Iid, applied.State, applied.Revision.ShortHead);
        return (approve ? ApprovedStatus : "Approval withdrawn", true);
    }
}

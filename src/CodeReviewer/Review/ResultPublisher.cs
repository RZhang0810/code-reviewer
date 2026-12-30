using CodeReviewer.GitLab;
using CodeReviewer.Persistence;
using CodeReviewer.Publication;

namespace CodeReviewer.Review;

/// <summary>Saves and publishes results in an order that can be repeated after a crash without losing or doubling anything.</summary>
internal sealed class ResultPublisher(
    IReviewPublisher publisher,
    IReviewStore reviews,
    JobProgress progress,
    ReviewerSettings settings,
    ILogger<ResultPublisher> logger)
{
    /// <summary>Returns the findings with their GitLab IDs, and a publishable problem when some could not be posted.</summary>
    public async Task<(IReadOnlyList<Finding> Findings, string? Problem)> PublishFindingsAsync(
        ReviewContext context,
        IReadOnlyList<Finding> findings,
        CancellationToken cancellationToken)
    {
        if (findings.Count == 0)
        {
            return (findings, null);
        }

        try
        {
            IReadOnlyList<Finding> published = await publisher.PublishFindingsAsync(
                context.Project,
                context.Job,
                findings,
                cancellationToken);
            await SaveAsync(published, cancellationToken);
            int missing = published.Count(finding => finding is { Blocking: true, DiscussionId: null, NoteId: null });
            return (published, missing == 0 ? null : $"{missing} blocking finding(s) have no GitLab discussion.");
        }
        catch (GitLabException exception)
        {
            string problem = HandleFailure(context, exception, "findings");
            IReadOnlyList<Finding> partial = await ReloadAsync(context, findings, cancellationToken);
            await SaveAsync(partial, cancellationToken);
            return (partial, problem);
        }
    }

    /// <summary>Reports recheck results in the existing discussions and returns a publishable problem, if any.</summary>
    public async Task<string?> PublishRechecksAsync(
        ReviewContext context,
        IReadOnlyList<RecheckResult> results,
        CancellationToken cancellationToken)
    {
        try
        {
            await publisher.PublishRechecksAsync(context.Project, context.Job, results, cancellationToken);
            return null;
        }
        catch (GitLabException exception)
        {
            return HandleFailure(context, exception, "recheck results");
        }
    }

    /// <summary>
    /// Publishes a saved outcome, marks it as published and advances the baseline. Every step can run again after a
    /// restart, because the saved outcome is the only input.
    /// </summary>
    public async Task<ReviewOutcome> PublishOutcomeAsync(
        ProjectContext project,
        ReviewJob job,
        string owner,
        ReviewOutcome outcome,
        CancellationToken cancellationToken)
    {
        await progress.ConfirmLeaseAsync(job, owner, JobStage.Publishing, cancellationToken);
        await ApplyRechecksAsync(outcome, cancellationToken);
        if (!outcome.PublicationCompleted)
        {
            await PublishSummaryAsync(project, job, outcome, cancellationToken);
            await progress.ConfirmLeaseAsync(job, owner, JobStage.Publishing, cancellationToken);
            outcome = outcome with { PublicationCompleted = true };
            await reviews.SaveOutcomeAsync(outcome, cancellationToken);
        }

        await AdvanceBaselineAsync(project, job, owner, outcome, cancellationToken);
        return outcome;
    }

    private async Task PublishSummaryAsync(
        ProjectContext project,
        ReviewJob job,
        ReviewOutcome outcome,
        CancellationToken cancellationToken)
    {
        try
        {
            await publisher.PublishOutcomeAsync(project, job, outcome, cancellationToken);
        }
        catch (GitLabException exception)
        {
            throw new ReviewFailedException(
                "The review finished, but its summary could not be published.",
                exception.IsTransient,
                exception);
        }
    }

    /// <summary>
    /// A temporary failure is retried with the saved results. A lasting one, or the last attempt, makes the review
    /// partial instead of losing it.
    /// </summary>
    private string HandleFailure(ReviewContext context, GitLabException exception, string subject)
    {
        logger.LogWarning(
            "{Project} !{Iid}: the {Subject} were not published: {Reason}",
            context.Project.Alias,
            context.MergeRequest.Iid,
            subject,
            exception.Message);
        if (exception.IsTransient && context.Job.Attempt < settings.Limits.MaxJobAttempts)
        {
            throw new ReviewFailedException($"GitLab did not accept the {subject} yet.", retryable: true, exception);
        }

        return $"The {subject} could not all be published in GitLab ({exception.Failure}).";
    }

    private async Task SaveAsync(IEnumerable<Finding> findings, CancellationToken cancellationToken)
    {
        foreach (Finding finding in findings)
        {
            await reviews.SaveFindingAsync(finding, cancellationToken);
        }
    }

    /// <summary>Picks up the IDs of findings that were posted before the failure.</summary>
    private async Task<IReadOnlyList<Finding>> ReloadAsync(
        ReviewContext context,
        IReadOnlyList<Finding> findings,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Finding> stored = await reviews.ListFindingsAsync(context.MergeRequest, cancellationToken);
        Dictionary<string, Finding> byId = stored
            .Where(finding => finding.LastJobId == context.Job.Id)
            .ToDictionary(finding => finding.IssueId, StringComparer.OrdinalIgnoreCase);
        return findings.Select(finding => byId.GetValueOrDefault(finding.IssueId, finding)).ToList();
    }

    /// <summary>Only a recheck changes the status of an earlier finding.</summary>
    private async Task ApplyRechecksAsync(ReviewOutcome outcome, CancellationToken cancellationToken)
    {
        if (outcome.Rechecks.Count == 0)
        {
            return;
        }

        Dictionary<string, RecheckResult> results = outcome.Rechecks
            .ToDictionary(result => result.IssueId, StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<Finding> stored = await reviews.ListFindingsAsync(outcome.MergeRequest, cancellationToken);
        await SaveAsync(
            stored
                .Where(finding => results.ContainsKey(finding.IssueId))
                .Select(finding => ApplyRecheck(finding, results[finding.IssueId], outcome.JobId)),
            cancellationToken);
    }

    public static Finding ApplyRecheck(Finding finding, RecheckResult result, Guid jobId) => finding with
    {
        LastRecheckVerdict = result.Verdict,
        Status = result.Verdict switch
        {
            RecheckVerdict.StillPresent => FindingStatus.Open,
            // An inconclusive check or a later fix cannot undo an earlier human dismissal.
            _ when finding.Status == FindingStatus.Dismissed => FindingStatus.Dismissed,
            RecheckVerdict.Fixed => FindingStatus.Fixed,
            RecheckVerdict.IntentionallyDismissed => FindingStatus.Dismissed,
            _ => FindingStatus.Uncertain
        },
        LastJobId = jobId
    };

    private async Task AdvanceBaselineAsync(
        ProjectContext project,
        ReviewJob job,
        string owner,
        ReviewOutcome outcome,
        CancellationToken cancellationToken)
    {
        if (outcome is not { State: JobState.Completed, EffectiveScope: ReviewScopeKind.Full, PublicationCompleted: true })
        {
            return;
        }

        ReviewBaseline baseline = new(outcome.MergeRequest, outcome.JobId, outcome.Revision, outcome.Depth, outcome.FinishedAt);
        if (await reviews.TryAdvanceBaselineAsync(baseline, owner, cancellationToken))
        {
            return;
        }

        await progress.ConfirmLeaseAsync(job, owner, JobStage.Publishing, cancellationToken);
        logger.LogWarning(
            "{Project} !{Iid}: the review was published, but its baseline was not saved, so a later incremental review may cover more.",
            project.Alias,
            job.MergeRequest.Iid);
    }
}

using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;
using CodeReviewer.Secrets;

namespace CodeReviewer.Review;

/// <summary>Runs one leased job from preparation to publication. Finished steps are reused after a restart.</summary>
internal sealed class ReviewPipeline(
    IReviewPreparer preparer,
    JobDiagnostics diagnostics,
    CiFailureReader ciFailures,
    ReviewerStage reviewerStage,
    VerifierStage verifierStage,
    RecheckStage recheckStage,
    CheckoutGuard checkoutGuard,
    CurrentRevisionGuard revisionGuard,
    JobProgress progress,
    ResultPublisher results,
    OutcomeBuilder outcomes,
    IReviewStore reviews,
    ISecretRedactor redactor,
    ReviewerSettings settings,
    HostIdentity host,
    TimeProvider time) : IReviewPipeline
{
    /// <summary>
    /// How long reviewers wait for diagnostics. Most builds finish in this time. Reviewers that start without the
    /// results are told so.
    /// </summary>
    private static readonly TimeSpan ReviewerDiagnosticsWait = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Models stop this long before the job deadline. The job is cancelled at the deadline, so without a reserve a slow
    /// model would also cost the results that the others already delivered.
    /// </summary>
    private static readonly TimeSpan PublicationReserve = TimeSpan.FromMinutes(10);

    public async Task<ReviewOutcome> RunAsync(ProjectContext project, ReviewJob job, CancellationToken cancellationToken)
    {
        string owner = job.LeaseOwner ?? host.LeaseOwner;
        ReviewOutcome? saved = await reviews.GetOutcomeAsync(job.Id, cancellationToken);
        if (saved is not null)
        {
            // An outcome is saved only after its findings were published, so only the summary can be missing.
            return await results.PublishOutcomeAsync(project, job, owner, saved, cancellationToken);
        }

        await progress.EnterAsync(project, job, owner, JobStage.Preparing, cancellationToken);
        await using PreparedReview prepared = await preparer.PrepareAsync(project, job, cancellationToken);
        ReviewContext context = CreateContext(prepared, owner);
        ReviewOutcome outcome = await progress.RunWithUpdatesAsync(
            project,
            context.Job,
            () => context.Scope == ReviewScopeKind.Recheck
                ? RecheckAsync(context, cancellationToken)
                : ReviewAsync(context, cancellationToken),
            cancellationToken);

        await progress.ConfirmLeaseAsync(context.Job, owner, JobStage.Publishing, cancellationToken);
        await reviews.SaveOutcomeAsync(outcome, cancellationToken);
        return await results.PublishOutcomeAsync(project, context.Job, owner, outcome, cancellationToken);
    }

    private ReviewContext CreateContext(PreparedReview prepared, string owner)
    {
        ReviewJob job = prepared.Job;
        int jobMinutes = job.Request.Depth == ReviewDepth.InDepth
            ? settings.Limits.InDepthJobMinutes
            : settings.Limits.GeneralJobMinutes;
        return new ReviewContext
        {
            Project = prepared.Project,
            Job = job,
            LeaseOwner = owner,
            Revision = job.Revision ?? prepared.Checkout.Revision,
            Scope = job.EffectiveScope ?? job.Request.Scope.Kind,
            Evidence = prepared.Evidence,
            Checkout = prepared.Checkout,
            Deadline = (job.DeadlineAt ?? time.GetUtcNow().AddMinutes(jobMinutes)) - PublicationReserve,
            Text = new ModelTextCleaner(redactor, prepared.Checkout.Layout),
            Paths = new ChangedPathIndex(prepared.Evidence, prepared.Checkout.Layout.SourceDirectory)
        };
    }

    private async Task<ReviewOutcome> ReviewAsync(ReviewContext context, CancellationToken cancellationToken)
    {
        await using DiagnosticsTracker tracker = diagnostics.Start(context, cancellationToken);
        await EnterAsync(context, JobStage.Reviewing, cancellationToken);
        DiagnosticsReport? forReviewers = await WaitAsync(tracker, context, ReviewerDiagnosticsWait, cancellationToken);
        ReviewerResults reviewers = await reviewerStage.RunAsync(context, forReviewers, cancellationToken);

        bool needsVerifier = VerifierStage.NeedsVerifier(reviewers) || context.Evidence.RecheckTargets.Count > 0;
        context = await BeginVerificationAsync(context, needsVerifier, cancellationToken);
        DiagnosticsReport? forVerifier = await tracker.WaitAsync(TimeSpan.Zero, cancellationToken);
        VerificationResult verification = await verifierStage.RunAsync(context, reviewers, forVerifier, cancellationToken);
        RecheckStageResult recheck = await recheckStage.RunAsync(context, cancellationToken);
        await checkoutGuard.EnsureUnchangedAsync(context, cancellationToken);
        TimeSpan limit = context.Project.Settings.RequireBuild
            ? TimeSpan.MaxValue
            : TimeSpan.FromMinutes(settings.Limits.BuildTimeoutMinutes);
        DiagnosticsReport report = await WaitAsync(tracker, context, limit, cancellationToken)
            ?? JobDiagnostics.CreateUnfinished(context.Project, "Diagnostics were still running or queued when the wait ended.");

        await EnterAsync(context, JobStage.Publishing, cancellationToken);
        await revisionGuard.EnsureCurrentAsync(context, cancellationToken);
        return await PublishAsync(context, reviewers, verification, recheck, report, cancellationToken);
    }

    private async Task<ReviewOutcome> PublishAsync(
        ReviewContext context,
        ReviewerResults reviewers,
        VerificationResult verification,
        RecheckStageResult recheck,
        DiagnosticsReport report,
        CancellationToken cancellationToken)
    {
        FindingConsolidator consolidator = new(context, reviewers, verification, context.Evidence.PriorFindings);
        (IReadOnlyList<Finding> findings, string? problem) = await results.PublishFindingsAsync(
            context,
            consolidator.CreateFindings(),
            cancellationToken);

        // A fresh confirmation has the latest location and already has a reply. Never overwrite it with a
        // conflicting recheck of the old location, or publish a second reply for the same issue.
        HashSet<string> confirmed = findings.Select(finding => finding.IssueId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<RecheckResult> remaining = recheck.Results.Where(result => !confirmed.Contains(result.IssueId)).ToList();
        List<RecheckResult> replies = remaining
            .Where(result => result.Verdict is RecheckVerdict.StillPresent or RecheckVerdict.Uncertain)
            .ToList();
        string? recheckProblem = replies.Count == 0
            ? null
            : await results.PublishRechecksAsync(context, replies, cancellationToken);
        return outcomes.CreateForReview(
            context,
            reviewers,
            verification,
            findings,
            consolidator.CreateUncertainties(),
            remaining,
            recheck.Verifications,
            report,
            problem,
            recheckProblem);
    }

    private async Task<ReviewOutcome> RecheckAsync(ReviewContext context, CancellationToken cancellationToken)
    {
        context = await BeginVerificationAsync(context, needsVerifier: true, cancellationToken);
        RecheckStageResult recheck = await recheckStage.RunAsync(context, cancellationToken);
        await checkoutGuard.EnsureUnchangedAsync(context, cancellationToken);

        await EnterAsync(context, JobStage.Publishing, cancellationToken);
        await revisionGuard.EnsureCurrentAsync(context, cancellationToken);
        string? problem = await results.PublishRechecksAsync(context, recheck.Results, cancellationToken);
        List<Finding> stillPresent = recheck.Issues
            .Zip(recheck.Results)
            .Where(pair => pair.Second.Verdict == RecheckVerdict.StillPresent)
            .Select(pair => ResultPublisher.ApplyRecheck(pair.First, pair.Second, context.Job.Id))
            .ToList();
        return outcomes.CreateForRecheck(context, recheck, stillPresent, problem);
    }

    private async Task<ReviewContext> BeginVerificationAsync(
        ReviewContext context,
        bool needsVerifier,
        CancellationToken cancellationToken)
    {
        GitLabMergeRequest? current = await revisionGuard.CheckEarlyAsync(context, cancellationToken);
        await EnterAsync(context, JobStage.Verifying, cancellationToken);
        // A retry of publication reuses the saved verdicts and needs no new job logs.
        return current is null || !needsVerifier || context.Job.Stage == JobStage.Publishing
            ? context
            : context with { CiFailures = await ciFailures.ReadAsync(context, current, cancellationToken) };
    }

    private Task EnterAsync(ReviewContext context, JobStage stage, CancellationToken cancellationToken) =>
        progress.EnterAsync(context.Project, context.Job, context.LeaseOwner, stage, cancellationToken);

    /// <summary>Waits for diagnostics no longer than the limit and never into the time reserved for publication.</summary>
    private Task<DiagnosticsReport?> WaitAsync(
        DiagnosticsTracker tracker,
        ReviewContext context,
        TimeSpan limit,
        CancellationToken cancellationToken)
    {
        TimeSpan remaining = context.Deadline - time.GetUtcNow();
        return tracker.WaitAsync(remaining < limit ? remaining : limit, cancellationToken);
    }
}

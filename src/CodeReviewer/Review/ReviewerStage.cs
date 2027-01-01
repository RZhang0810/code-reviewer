using CodeReviewer.Models;
using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <summary>Runs all configured reviewers in parallel and saves each result, so a restart repeats only missing ones.</summary>
internal sealed class ReviewerStage(
    AgentTurns turns,
    CheckoutGuard checkoutGuard,
    IReviewStore reviews,
    ReviewerSettings settings,
    ILogger<ReviewerStage> logger)
{
    public async Task<ReviewerResults> RunAsync(
        ReviewContext context,
        DiagnosticsReport? diagnostics,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ReviewerRecord> saved = await reviews.ListReviewersAsync(context.Job.Id, cancellationToken);
        List<AgentAssignment> assignments = settings.Models.Reviewers.DistinctBy(reviewer => reviewer.Agent).ToList();
        List<AgentAssignment> pending = assignments
            .Where(assignment => saved.All(record => record.Outcome.AgentKey != assignment.Agent))
            .ToList();
        ReviewerRun[] runs = await Task.WhenAll(
            pending.Select(assignment => RunReviewerAsync(context, assignment, diagnostics, cancellationToken)));

        // Without this check a review could describe source that a model changed.
        await checkoutGuard.EnsureUnchangedAsync(context, cancellationToken);

        List<ReviewerRecord> records = OrderAsConfigured(assignments, [.. saved, .. runs.Select(run => run.Record)]);
        if (!records.Any(ReviewerResults.IsUsable))
        {
            throw new ReviewFailedException(DescribeTotalFailure(records), retryable: runs.Any(run => run.MayRecover));
        }

        return await NumberAsync(context, records, cancellationToken);
    }

    private async Task<ReviewerRun> RunReviewerAsync(
        ReviewContext context,
        AgentAssignment assignment,
        DiagnosticsReport? diagnostics,
        CancellationToken cancellationToken)
    {
        try
        {
            ReviewerConversation conversation = new(
                turns,
                context,
                assignment,
                diagnostics,
                settings.Limits.MaxContinuationBatches);
            ReviewerRun run = await conversation.RunAsync(cancellationToken);
            logger.LogInformation(
                "{Project} !{Iid}: reviewer {Agent} needed {Turns} turn(s) and {Duration:hh\\:mm\\:ss}. "
                + "Kept {Kept} finding(s) and discarded {Discarded} pre-existing.",
                context.Project.Alias,
                context.MergeRequest.Iid,
                assignment.Agent,
                run.Turns,
                run.Record.Outcome.Duration,
                run.Record.Candidates.Count,
                run.PreExistingCount);
            if (ReviewerResults.IsUsable(run.Record))
            {
                await reviews.SaveReviewerAsync(context.Job.Id, run.Record, cancellationToken);
            }

            return run;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // One reviewer must never discard the work of the others.
            logger.LogError(
                exception,
                "{Project} !{Iid}: reviewer {Agent} failed unexpectedly.",
                context.Project.Alias,
                context.MergeRequest.Iid,
                assignment.Agent);
            return CreateFailedRun(assignment);
        }
    }

    private ReviewerRun CreateFailedRun(AgentAssignment assignment)
    {
        ReviewerOutcome outcome = new()
        {
            AgentKey = assignment.Agent,
            DisplayName = turns.GetDisplayName(assignment.Agent),
            Completed = false,
            FailureReason = AgentTurns.Describe(AgentTurnStatus.Failed),
            InspectedFiles = [],
            SkippedFiles = [],
            Limitations = []
        };
        return new ReviewerRun(new ReviewerRecord(outcome, [], MetadataAssessment.NotVerified), MayRecover: true);
    }

    private static List<ReviewerRecord> OrderAsConfigured(
        List<AgentAssignment> assignments,
        IReadOnlyList<ReviewerRecord> records) =>
        records
            .OrderBy(record => assignments.FindIndex(assignment => assignment.Agent == record.Outcome.AgentKey))
            .ThenBy(record => record.Outcome.AgentKey, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Saves the final IDs and the failed reviewers. Failures are saved only here, so a job that is retried because
    /// nobody answered starts those reviewers again, while verified candidate IDs can no longer shift.
    /// </summary>
    private async Task<ReviewerResults> NumberAsync(
        ReviewContext context,
        List<ReviewerRecord> records,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ReviewerRecord> numbered = CandidateNumbering.Assign(context.Job.Id, records);
        foreach (ReviewerRecord record in numbered)
        {
            await reviews.SaveReviewerAsync(context.Job.Id, record, cancellationToken);
        }

        return new ReviewerResults(numbered);
    }

    private static string DescribeTotalFailure(List<ReviewerRecord> records)
    {
        if (records.Count == 0)
        {
            return "No reviewer is configured.";
        }

        IEnumerable<string> reasons = records.Select(record => $"{record.Outcome.DisplayName}: {record.Outcome.FailureReason}");
        return $"No reviewer returned a usable assessment. {string.Join(". ", reasons)}.";
    }
}

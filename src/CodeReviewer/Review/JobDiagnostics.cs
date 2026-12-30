using CodeReviewer.Diagnostics;
using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <summary>Runs the diagnostics of a job once and reuses the saved report after a restart.</summary>
internal sealed class JobDiagnostics(
    IDiagnosticsRunner runner,
    IReviewStore reviews,
    TimeProvider time,
    ILogger<JobDiagnostics> logger)
{
    public DiagnosticsTracker Start(ReviewContext context, CancellationToken cancellationToken) =>
        new(token => RunAsync(context, token), time, cancellationToken);

    /// <summary>A report for diagnostics that never finished. It counts as a gap when the project requires builds.</summary>
    public static DiagnosticsReport CreateUnfinished(ProjectContext project, string reason) => new(
    [
        new DiagnosticCheck("Diagnostics", DiagnosticState.Skipped, reason, project.Settings.RequireBuild, [])
    ]);

    private async Task<DiagnosticsReport> RunAsync(ReviewContext context, CancellationToken cancellationToken)
    {
        // The caller continues with the review, so this must not run on its thread until the first real wait.
        await Task.Yield();
        try
        {
            DiagnosticsReport? saved = await reviews.GetDiagnosticsAsync(context.Job.Id, cancellationToken);
            if (saved is not null)
            {
                return saved;
            }

            DiagnosticsReport report = await runner.RunAsync(
                context.Project,
                context.Checkout,
                context.Evidence.Full,
                context.Revision.BaseSha,
                cancellationToken);
            await reviews.SaveDiagnosticsAsync(context.Job.Id, report, cancellationToken);
            return report;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(
                exception,
                "{Project} !{Iid}: diagnostics failed unexpectedly.",
                context.Project.Alias,
                context.MergeRequest.Iid);
            return CreateUnfinished(context.Project, "The diagnostics failed unexpectedly.");
        }
    }
}

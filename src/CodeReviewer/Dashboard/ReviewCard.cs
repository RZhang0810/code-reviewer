using CodeReviewer.Review;

namespace CodeReviewer.Dashboard;

/// <summary>An active review.</summary>
/// <param name="Project">Project alias.</param>
/// <param name="Iid">Merge request number.</param>
/// <param name="Subject">Null until the review was prepared.</param>
/// <param name="Description">Depth, scope and commit.</param>
/// <param name="IsRunning">False while the review waits in the queue.</param>
/// <param name="IsPaused">True while a failed attempt waits before the next one.</param>
/// <param name="Notice">Something that explains the state better than the steps, such as the place in the queue.</param>
/// <param name="Steps">Empty while the review waits in the queue.</param>
internal sealed record ReviewCard(
    Guid JobId,
    string Project,
    long Iid,
    ReviewSubject? Subject,
    string Description,
    bool IsRunning,
    bool IsPaused,
    string? Notice,
    TimeSpan Elapsed,
    IReadOnlyList<ReviewStep> Steps)
{
    /// <summary>The step that is running now. Null for a queued review.</summary>
    public ReviewStep? Current =>
        Steps.LastOrDefault(step => step.State == StepState.Working && step.Name != ReviewSteps.BuildCheck)
            ?? Steps.LastOrDefault(step => step.State == StepState.Working);
}

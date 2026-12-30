namespace CodeReviewer.Recovery;

/// <summary>What happens to a job after an attempt.</summary>
/// <param name="Kind">The next step.</param>
/// <param name="State">The terminal state. Set only for <see cref="JobDecisionKind.Finish"/>.</param>
/// <param name="Detail">Publishable reason, or null after a published outcome.</param>
/// <param name="Delay">Wait before the next attempt. Set only for <see cref="JobDecisionKind.RetryLater"/>.</param>
internal sealed record JobDecision(JobDecisionKind Kind, JobState? State, string? Detail, TimeSpan Delay)
{
    public static JobDecision Abandon { get; } = new(JobDecisionKind.Abandon, null, null, TimeSpan.Zero);

    public static JobDecision Finish(JobState state, string? detail) =>
        new(JobDecisionKind.Finish, state, detail, TimeSpan.Zero);

    public static JobDecision Replace(string detail) => new(JobDecisionKind.Replace, null, detail, TimeSpan.Zero);

    public static JobDecision Requeue(string detail) => new(JobDecisionKind.Requeue, null, detail, TimeSpan.Zero);

    public static JobDecision RetryLater(string detail, TimeSpan delay) =>
        new(JobDecisionKind.RetryLater, null, detail, delay);
}

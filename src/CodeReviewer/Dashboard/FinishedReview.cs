namespace CodeReviewer.Dashboard;

/// <summary>A review that ended, also before this window was opened.</summary>
internal sealed record FinishedReview(
    Guid JobId,
    DateTimeOffset Time,
    string Project,
    long Iid,
    string Description,
    JobState State,
    string Result,
    TimeSpan Duration);

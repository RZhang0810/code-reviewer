namespace CodeReviewer.Dashboard;

/// <summary>An enabled project.</summary>
/// <param name="Problem">Why it is not ready. Null when it is.</param>
/// <param name="Reviews">Published reviews in the stored history.</param>
/// <param name="LastReview">Time since the last one.</param>
internal sealed record ProjectLine(string Alias, long ProjectId, string? Problem, int Reviews, TimeSpan? LastReview)
{
    public bool IsReady => Problem is null;
}

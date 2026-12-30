namespace CodeReviewer.Recovery;

internal static class JobDeadline
{
    /// <summary>The latest end of a job that starts its lifetime at <paramref name="start"/>.</summary>
    public static DateTimeOffset From(DateTimeOffset start, ReviewDepth depth, LimitSettings limits) =>
        start.AddMinutes(depth == ReviewDepth.InDepth ? limits.InDepthJobMinutes : limits.GeneralJobMinutes);
}

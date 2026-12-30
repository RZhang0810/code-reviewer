using System.Globalization;

namespace CodeReviewer.Publication;

/// <summary>Fixed wording for enum values, times and durations in published text.</summary>
internal static class ReviewLabels
{
    /// <summary>The scope a job covers, or the requested scope until preparation has decided.</summary>
    public static ReviewScopeKind Scope(ReviewJob job) => job.EffectiveScope ?? job.Request.Scope.Kind;

    public static string Depth(ReviewDepth depth) => depth == ReviewDepth.InDepth ? "In-depth" : "General";

    public static string Scope(ReviewScopeKind scope) => scope switch
    {
        ReviewScopeKind.Full => "Full merge request",
        ReviewScopeKind.Focused => "Focused",
        ReviewScopeKind.Incremental => "Incremental",
        _ => "Recheck of earlier findings"
    };

    /// <summary>Continues a sentence such as "The last run ...".</summary>
    public static string Ended(JobState state) => state switch
    {
        JobState.Cancelled => "was cancelled",
        JobState.Superseded => "was superseded by a change",
        _ => "failed"
    };

    public static string Status(FindingStatus status) => status switch
    {
        FindingStatus.Open => "Open",
        FindingStatus.Fixed => "Fixed",
        FindingStatus.Dismissed => "Dismissed",
        _ => "Uncertain"
    };

    public static string Verdict(RecheckVerdict verdict) => verdict switch
    {
        RecheckVerdict.Fixed => "Fixed",
        RecheckVerdict.StillPresent => "Still present",
        RecheckVerdict.IntentionallyDismissed => "Intentionally dismissed",
        _ => "Uncertain"
    };

    public static string Disposition(FindingDisposition disposition) => disposition switch
    {
        FindingDisposition.PreExisting => "Pre-existing",
        FindingDisposition.OutOfScope => "Out of scope",
        _ => disposition.ToString()
    };

    public static string Check(DiagnosticState state) => state switch
    {
        DiagnosticState.NotApplicable => "Not applicable",
        _ => state.ToString()
    };

    public static string Provenance(DiagnosticProvenance provenance) => provenance switch
    {
        DiagnosticProvenance.Introduced => "introduced by this merge request",
        DiagnosticProvenance.PreExisting => "already present before",
        _ => "origin unknown"
    };

    public static string Time(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";

    public static string Duration(TimeSpan duration) => duration switch
    {
        { TotalHours: >= 1 } => $"{(int)duration.TotalHours} h {duration.Minutes} min",
        { TotalMinutes: >= 1 } => $"{duration.Minutes} min {duration.Seconds} s",
        _ => $"{Math.Max(0, duration.Seconds)} s"
    };
}

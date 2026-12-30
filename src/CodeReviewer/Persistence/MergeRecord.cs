namespace CodeReviewer.Persistence;

/// <summary>The latest final check or merge attempt.</summary>
/// <param name="JobId">The review whose result allows the merge. A record counts only for this review.</param>
/// <param name="Fingerprint">Identifies the merge request data that was checked.</param>
/// <param name="Reason">Short fixed text for the summary. It never holds text from a model or a comment.</param>
/// <param name="NoteId">The comment behind an objection.</param>
/// <param name="Agent">Who did the final check.</param>
internal sealed record MergeRecord(
    Guid JobId,
    RevisionIdentity Revision,
    string Fingerprint,
    MergeState State,
    DateTimeOffset At,
    string? Reason = null,
    long? NoteId = null,
    string? Agent = null);

namespace CodeReviewer.Persistence;

/// <summary>A planned GitLab write, saved before it is sent.</summary>
/// <param name="Key">Unique within the merge request, for example <c>summary</c>, <c>finding:CR-1A2B3C4D</c> or <c>reply:123:refusal</c>.</param>
/// <param name="Marker">Hidden marker placed in the note, used to find it after an unclear result.</param>
/// <param name="BodyHash">Hash of the last body sent, used to skip unchanged updates.</param>
/// <param name="Attempts">How many times a write was sent.</param>
/// <param name="Delivered">True once GitLab confirmed the write.</param>
public sealed record PublicationIntent(
    MergeRequestKey MergeRequest,
    string Key,
    PublicationKind Kind,
    string Marker,
    string? BodyHash,
    int Attempts,
    bool Delivered,
    string? DiscussionId,
    long? NoteId);

namespace CodeReviewer.Publication;

/// <summary>GitLab IDs of a note that exists.</summary>
internal sealed record DeliveredNote(string? DiscussionId, long NoteId);

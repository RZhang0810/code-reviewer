namespace CodeReviewer.Merging;

/// <summary>What the summary says about the automatic merge.</summary>
/// <param name="Text">Short fixed text without anything from a model or a comment.</param>
/// <param name="NoteId">The comment to link, if there is one.</param>
internal sealed record MergeStatus(string Text, long? NoteId = null);

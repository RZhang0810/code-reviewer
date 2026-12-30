namespace CodeReviewer.Commands;

/// <summary>A place in the repository that supports an answer. Untrusted model output.</summary>
internal sealed record AnswerReference(string? Path, int? Line);

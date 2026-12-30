namespace CodeReviewer.Publication;

/// <summary>A short answer to one command.</summary>
/// <param name="MergeRequest">Target merge request.</param>
/// <param name="NoteId">The command's note.</param>
/// <param name="Purpose">Stable purpose such as <c>refusal</c>, <c>busy</c>, <c>answer</c>. One reply exists per note and purpose.</param>
/// <param name="DiscussionId">Discussion to answer in, or null for a plain top-level comment.</param>
/// <param name="Markdown">Trusted Markdown. Escape any untrusted part with <see cref="GitLabMarkdown"/> first.</param>
public sealed record CommandReply(
    MergeRequestKey MergeRequest,
    long NoteId,
    string Purpose,
    string? DiscussionId,
    string Markdown);

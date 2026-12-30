namespace CodeReviewer.Persistence;

/// <summary>The minimal data kept from one event. No comment text, payload, header or URL is stored.</summary>
/// <param name="Project">The verified project.</param>
/// <param name="DeliveryKey">
/// Unique delivery ID: <c>webhook-id</c>, the legacy <c>Idempotency-Key</c>, or <c>reconcile:note:{id}</c>.
/// </param>
/// <param name="Kind">How the entry is processed.</param>
/// <param name="MergeRequestIid">Null when a pipeline event does not name a merge request.</param>
/// <param name="NoteId">Required for commands.</param>
/// <param name="AuthorId">Required for commands.</param>
/// <param name="PipelineId">Set for pipeline events.</param>
/// <param name="CommitSha">Pipeline commit, used to find affected merge requests.</param>
/// <param name="OccurredAt">Event time when known, otherwise the time it was received.</param>
public sealed record NewInboxEntry(
    ProjectKey Project,
    string DeliveryKey,
    InboxKind Kind,
    long? MergeRequestIid,
    long? NoteId,
    long? AuthorId,
    long? PipelineId,
    string? CommitSha,
    DateTimeOffset OccurredAt);

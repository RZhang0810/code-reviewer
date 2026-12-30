namespace CodeReviewer.Persistence;

public interface IPublicationStore
{
    Task<PublicationIntent?> GetAsync(MergeRequestKey mergeRequest, string key, CancellationToken cancellationToken);

    /// <summary>Creates the intent, or returns the existing one with the same key unchanged.</summary>
    Task<PublicationIntent> BeginAsync(
        MergeRequestKey mergeRequest,
        string key,
        PublicationKind kind,
        string marker,
        CancellationToken cancellationToken);

    /// <summary>Counts an attempt. Call it just before sending the request.</summary>
    Task RecordAttemptAsync(MergeRequestKey mergeRequest, string key, CancellationToken cancellationToken);

    /// <summary>Saves the GitLab IDs and the hash of the body that was accepted.</summary>
    Task ConfirmAsync(
        MergeRequestKey mergeRequest,
        string key,
        string bodyHash,
        string? discussionId,
        long noteId,
        CancellationToken cancellationToken);

    /// <summary>Forgets the GitLab IDs when the note was deleted, so it can be created again.</summary>
    Task ResetAsync(MergeRequestKey mergeRequest, string key, CancellationToken cancellationToken);

    Task<IReadOnlyList<PublicationIntent>> ListAsync(MergeRequestKey mergeRequest, CancellationToken cancellationToken);
}

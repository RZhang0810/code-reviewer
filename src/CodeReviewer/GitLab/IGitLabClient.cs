using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.GitLab;

/// <summary>
/// GitLab operations for one configured project. Every URL is built from trusted configuration. List methods follow
/// pagination to the end. Reads retry transient failures with bounded backoff and respect rate limits. Writes are
/// sent once: an unclear result throws <see cref="GitLabFailure.Ambiguous"/>. There is deliberately no method to
/// push, edit a merge request or change project settings.
/// </summary>
public interface IGitLabClient
{
    ProjectContext Project { get; }

    Task<GitLabUser> GetCurrentUserAsync(CancellationToken cancellationToken);

    Task<GitLabProject> GetProjectAsync(CancellationToken cancellationToken);

    /// <summary>Returns the effective membership, including inherited ones, or null when the user is not a member.</summary>
    Task<GitLabMember?> GetMemberAsync(long userId, CancellationToken cancellationToken);

    /// <summary>Lists webhooks, or returns null when the token's role cannot see them.</summary>
    Task<IReadOnlyList<GitLabWebhook>?> ListWebhooksAsync(CancellationToken cancellationToken);

    Task<GitLabMergeRequest> GetMergeRequestAsync(long iid, CancellationToken cancellationToken);

    /// <summary>Lists merge requests updated after a time, oldest update first. A null state returns all states.</summary>
    Task<IReadOnlyList<GitLabMergeRequest>> ListMergeRequestsAsync(
        string? state,
        DateTimeOffset? updatedAfter,
        CancellationToken cancellationToken);

    /// <summary>Lists diff versions, newest first.</summary>
    Task<IReadOnlyList<GitLabDiffVersion>> ListDiffVersionsAsync(long iid, CancellationToken cancellationToken);

    Task<IReadOnlyList<GitLabDiffFile>> ListDiffsAsync(long iid, CancellationToken cancellationToken);

    Task<IReadOnlyList<GitLabCommit>> ListCommitsAsync(long iid, CancellationToken cancellationToken);

    /// <summary>Returns the note, or null when it no longer exists.</summary>
    Task<GitLabNote?> GetNoteAsync(long iid, long noteId, CancellationToken cancellationToken);

    /// <summary>
    /// Checks the edit metadata of a note already read from this project's merge request. Throws
    /// <see cref="GitLabException"/> if GraphQL cannot confirm the note's identity and edit status.
    /// </summary>
    Task<bool> WasNoteTextEditedAsync(long noteId, CancellationToken cancellationToken);

    /// <summary>Lists notes created after an optional time, oldest first.</summary>
    Task<IReadOnlyList<GitLabNote>> ListNotesAsync(
        long iid,
        DateTimeOffset? createdAfter,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<GitLabDiscussion>> ListDiscussionsAsync(long iid, CancellationToken cancellationToken);

    /// <summary>Returns the discussion, or null when it no longer exists.</summary>
    Task<GitLabDiscussion?> GetDiscussionAsync(long iid, string discussionId, CancellationToken cancellationToken);

    /// <summary>Creates a plain, non-resolvable comment.</summary>
    Task<GitLabNote> CreateNoteAsync(long iid, string body, CancellationToken cancellationToken);

    Task<GitLabNote> UpdateNoteAsync(long iid, long noteId, string body, CancellationToken cancellationToken);

    /// <summary>Starts a discussion. A null position creates a standalone thread.</summary>
    Task<GitLabDiscussion> CreateDiscussionAsync(
        long iid,
        string body,
        NewDiffPosition? position,
        CancellationToken cancellationToken);

    Task<GitLabNote> ReplyAsync(long iid, string discussionId, string body, CancellationToken cancellationToken);

    /// <summary>Resolves a thread. Callers must confirm that the bot owns it and that the project allows this.</summary>
    Task ResolveDiscussionAsync(long iid, string discussionId, CancellationToken cancellationToken);

    /// <summary>Returns approval data, or null when this GitLab edition or role does not provide it.</summary>
    Task<GitLabApprovals?> GetApprovalsAsync(long iid, CancellationToken cancellationToken);

    /// <summary>Approve only the reviewed head. GitLab rejects a stale SHA.</summary>
    Task ApproveAsync(long iid, string headSha, CancellationToken cancellationToken);

    /// <summary>Withdraw only the authenticated bot's own approval.</summary>
    Task UnapproveAsync(long iid, CancellationToken cancellationToken);

    /// <summary>
    /// Merges now and always squashes. GitLab refuses when <paramref name="headSha"/> is not the current head. Only
    /// <see cref="Merging.MergeCoordinator"/> may call this, after its checks.
    /// </summary>
    Task<GitLabMergeRequest> MergeAsync(
        long iid,
        string headSha,
        bool deleteSourceBranch,
        CancellationToken cancellationToken);

    /// <summary>Lists pipelines GitLab associates with the merge request, newest first.</summary>
    Task<IReadOnlyList<GitLabPipeline>> ListPipelinesAsync(long iid, CancellationToken cancellationToken);

    Task<GitLabPipeline> GetPipelineAsync(long pipelineId, CancellationToken cancellationToken);

    Task<IReadOnlyList<GitLabPipelineJob>> ListPipelineJobsAsync(long pipelineId, CancellationToken cancellationToken);

    /// <summary>Returns the end of a job log, at most <paramref name="maxBytes"/>, or null when it is unavailable. Untrusted and unredacted.</summary>
    Task<string?> GetJobLogTailAsync(long jobId, int maxBytes, CancellationToken cancellationToken);

    /// <summary>Returns a commit by ID, or null when the project does not have it. Parent IDs are included.</summary>
    Task<IReadOnlyList<string>?> GetCommitParentsAsync(string sha, CancellationToken cancellationToken);

    Task<IReadOnlyList<GitLabReaction>> ListNoteReactionsAsync(long iid, long noteId, CancellationToken cancellationToken);

    Task<GitLabReaction> AddNoteReactionAsync(long iid, long noteId, string name, CancellationToken cancellationToken);

    Task RemoveNoteReactionAsync(long iid, long noteId, long reactionId, CancellationToken cancellationToken);
}

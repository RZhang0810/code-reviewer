using System.Globalization;
using System.Text.Json;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.GitLab.Wire;

namespace CodeReviewer.GitLab;

/// <summary>
/// Project routes use the numeric project ID from the configuration. Lists that can shift while they are read are
/// deduplicated by ID.
/// </summary>
internal sealed class GitLabClient(
    ProjectContext project,
    GitLabConnection connection,
    JobLogReader jobLogs) : IGitLabClient
{
    private readonly GitLabJsonApi _api = new(connection);

    public ProjectContext Project { get; } = project;

    private long ProjectId => Project.Key.ProjectId;

    public Task<GitLabUser> GetCurrentUserAsync(CancellationToken cancellationToken) =>
        _api.SendAsync<GitLabUser>(GitLabRequest.Get($"user"), cancellationToken);

    public Task<GitLabProject> GetProjectAsync(CancellationToken cancellationToken) =>
        _api.SendAsync<GitLabProject>(GitLabRequest.Get($"projects/{ProjectId}"), cancellationToken);

    public Task<GitLabMember?> GetMemberAsync(long userId, CancellationToken cancellationToken) =>
        _api.FindAsync<GitLabMember>(
            GitLabRequest.Get($"projects/{ProjectId}/members/all/{userId}"),
            cancellationToken);

    public async Task<IReadOnlyList<GitLabWebhook>?> ListWebhooksAsync(CancellationToken cancellationToken)
    {
        try
        {
            List<GitLabWebhook> webhooks = await _api.ListAsync<GitLabWebhook>(
                GitLabRequest.Get($"projects/{ProjectId}/hooks"),
                cancellationToken);
            return [.. webhooks.Select(webhook => webhook with { Url = RemovePrivateParts(webhook.Url) })];
        }
        catch (GitLabException exception) when (exception.Failure
            is GitLabFailure.Unauthorized or GitLabFailure.Forbidden or GitLabFailure.NotFound)
        {
            return null;
        }
    }

    public async Task<GitLabMergeRequest> GetMergeRequestAsync(long iid, CancellationToken cancellationToken)
    {
        GitLabMergeRequest mergeRequest = await _api.SendAsync<GitLabMergeRequest>(
            GitLabRequest.Get($"projects/{ProjectId}/merge_requests/{iid}"),
            cancellationToken);
        return HideUncheckedConflicts(mergeRequest);
    }

    /// <summary>
    /// Page numbers alone can skip an item: when a merge request is updated during paging it moves to the end, and every
    /// later one shifts forward by one place. After a full page the list therefore restarts at the last update time
    /// seen, and repeated items are merged by IID. This leaves no gap before the newest update time returned, unless
    /// more than a page of updates share one millisecond. An update that is saved while the list is read can still be
    /// missing at the end. Callers stay safe by starting the next call a short overlap before the newest update time
    /// they received.
    /// </summary>
    public async Task<IReadOnlyList<GitLabMergeRequest>> ListMergeRequestsAsync(
        string? state,
        DateTimeOffset? updatedAfter,
        CancellationToken cancellationToken)
    {
        GitLabRequest request = GitLabRequest.Get($"projects/{ProjectId}/merge_requests")
            .WithQuery("scope", "all")
            .WithQuery("state", state ?? "all")
            .WithQuery("order_by", "updated_at")
            .WithQuery("sort", "asc");
        Dictionary<long, GitLabMergeRequest> found = [];
        DateTimeOffset? windowStart = updatedAfter;
        do
        {
            windowStart = await ReadWindowAsync(request, windowStart, found, cancellationToken);
        }
        while (windowStart is not null);

        return [.. found.Values.OrderBy(item => item.UpdatedAt).ThenBy(item => item.Iid)];
    }

    public async Task<IReadOnlyList<GitLabDiffVersion>> ListDiffVersionsAsync(
        long iid,
        CancellationToken cancellationToken)
    {
        List<GitLabDiffVersion> versions = await _api.ListAsync<GitLabDiffVersion>(
            GitLabRequest.Get($"projects/{ProjectId}/merge_requests/{iid}/versions"),
            cancellationToken);
        return [.. versions.DistinctBy(version => version.Id).OrderByDescending(version => version.Id)];
    }

    public async Task<IReadOnlyList<GitLabDiffFile>> ListDiffsAsync(long iid, CancellationToken cancellationToken) =>
        await _api.ListAsync<GitLabDiffFile>(
            GitLabRequest.Get($"projects/{ProjectId}/merge_requests/{iid}/diffs"),
            cancellationToken);

    public async Task<IReadOnlyList<GitLabCommit>> ListCommitsAsync(long iid, CancellationToken cancellationToken)
    {
        List<GitLabCommit> commits = await _api.ListAsync<GitLabCommit>(
            GitLabRequest.Get($"projects/{ProjectId}/merge_requests/{iid}/commits"),
            cancellationToken);
        return [.. commits.DistinctBy(commit => commit.Id)];
    }

    public async Task<GitLabNote?> GetNoteAsync(long iid, long noteId, CancellationToken cancellationToken)
    {
        WireNote? note = await _api.FindAsync<WireNote>(
            GitLabRequest.Get($"projects/{ProjectId}/merge_requests/{iid}/notes/{noteId}"),
            cancellationToken);
        return note?.ToNote();
    }

    public async Task<bool> WasNoteTextEditedAsync(long noteId, CancellationToken cancellationToken)
    {
        // GitLab accepts Note in the query but returns the concrete note class in the ID.
        string numericId = noteId.ToString(CultureInfo.InvariantCulture);
        string id = $"gid://gitlab/Note/{numericId}";
        string query = $$"""
            { note(id: "{{id}}") { id last_edited_by: lastEditedBy { id } } }
            """;
        using JsonDocument response = await _api.SendAsync<JsonDocument>(GitLabRequest.GraphQL(query), cancellationToken);
        JsonElement root = response.RootElement;

        // GraphQL can return partial data with HTTP 200. Only an explicit null on the requested note rules out an edit.
        if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("errors", out _)
            || !root.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("note", out JsonElement note) || note.ValueKind != JsonValueKind.Object
            || !note.TryGetProperty("id", out JsonElement returnedId) || returnedId.ValueKind != JsonValueKind.String
            || !(returnedId.ValueEquals(id)
                || returnedId.ValueEquals($"gid://gitlab/DiscussionNote/{numericId}")
                || returnedId.ValueEquals($"gid://gitlab/DiffNote/{numericId}")
                || returnedId.ValueEquals($"gid://gitlab/LegacyDiffNote/{numericId}"))
            || !note.TryGetProperty("last_edited_by", out JsonElement editor)
            || editor.ValueKind is not (JsonValueKind.Null or JsonValueKind.Object))
        {
            throw new GitLabException(GitLabFailure.Unexpected, "GraphQL did not confirm the note's edit status.");
        }

        return editor.ValueKind != JsonValueKind.Null;
    }

    /// <summary>
    /// GitLab has no creation time filter for notes. Reading the newest ones first lets a short look-back stop early,
    /// and a note added meanwhile can only repeat an item, not hide one.
    /// </summary>
    public async Task<IReadOnlyList<GitLabNote>> ListNotesAsync(
        long iid,
        DateTimeOffset? createdAfter,
        CancellationToken cancellationToken)
    {
        GitLabRequest request = GitLabRequest.Get($"projects/{ProjectId}/merge_requests/{iid}/notes")
            .WithQuery("order_by", "created_at")
            .WithQuery("sort", "desc");
        DateTimeOffset oldest = createdAfter ?? DateTimeOffset.MinValue;
        Dictionary<long, GitLabNote> notes = [];
        await foreach (IReadOnlyList<WireNote> page in _api.PagesAsync<WireNote>(request, cancellationToken))
        {
            foreach (WireNote note in page.Where(note => note.CreatedAt >= oldest))
            {
                notes.TryAdd(note.Id, note.ToNote());
            }

            if (page.Any(note => note.CreatedAt < oldest))
            {
                break;
            }
        }

        return [.. notes.Values.OrderBy(note => note.CreatedAt).ThenBy(note => note.Id)];
    }

    public async Task<IReadOnlyList<GitLabDiscussion>> ListDiscussionsAsync(
        long iid,
        CancellationToken cancellationToken)
    {
        List<WireDiscussion> discussions = await _api.ListAsync<WireDiscussion>(
            GitLabRequest.Get($"projects/{ProjectId}/merge_requests/{iid}/discussions"),
            cancellationToken);
        return [.. discussions.DistinctBy(item => item.Id).Select(item => item.ToDiscussion())];
    }

    public async Task<GitLabDiscussion?> GetDiscussionAsync(
        long iid,
        string discussionId,
        CancellationToken cancellationToken)
    {
        WireDiscussion? discussion = await _api.FindAsync<WireDiscussion>(
            GitLabRequest.Get($"projects/{ProjectId}/merge_requests/{iid}/discussions/{discussionId}"),
            cancellationToken);
        return discussion?.ToDiscussion();
    }

    public async Task<GitLabNote> CreateNoteAsync(long iid, string body, CancellationToken cancellationToken)
    {
        WireNote note = await _api.SendAsync<WireNote>(
            GitLabRequest.Post($"projects/{ProjectId}/merge_requests/{iid}/notes", new { Body = body }),
            cancellationToken);
        return note.ToNote();
    }

    public async Task<GitLabNote> UpdateNoteAsync(
        long iid,
        long noteId,
        string body,
        CancellationToken cancellationToken)
    {
        WireNote note = await _api.SendAsync<WireNote>(
            GitLabRequest.Put($"projects/{ProjectId}/merge_requests/{iid}/notes/{noteId}", new { Body = body }),
            cancellationToken);
        return note.ToNote();
    }

    public async Task<GitLabDiscussion> CreateDiscussionAsync(
        long iid,
        string body,
        NewDiffPosition? position,
        CancellationToken cancellationToken)
    {
        object? wirePosition = position is null
            ? null
            : new
            {
                PositionType = "text",
                position.BaseSha,
                position.StartSha,
                position.HeadSha,
                position.OldPath,
                position.NewPath,
                position.OldLine,
                position.NewLine
            };
        WireDiscussion discussion = await _api.SendAsync<WireDiscussion>(
            GitLabRequest.Post(
                $"projects/{ProjectId}/merge_requests/{iid}/discussions",
                new { Body = body, Position = wirePosition }),
            cancellationToken);
        return discussion.ToDiscussion();
    }

    public async Task<GitLabNote> ReplyAsync(
        long iid,
        string discussionId,
        string body,
        CancellationToken cancellationToken)
    {
        WireNote note = await _api.SendAsync<WireNote>(
            GitLabRequest.Post(
                $"projects/{ProjectId}/merge_requests/{iid}/discussions/{discussionId}/notes",
                new { Body = body }),
            cancellationToken);
        return note.ToNote();
    }

    public Task ResolveDiscussionAsync(long iid, string discussionId, CancellationToken cancellationToken) =>
        _api.ExecuteAsync(
            GitLabRequest.Put(
                $"projects/{ProjectId}/merge_requests/{iid}/discussions/{discussionId}",
                new { Resolved = true }),
            cancellationToken);

    public async Task<GitLabApprovals?> GetApprovalsAsync(long iid, CancellationToken cancellationToken)
    {
        WireApprovals? approvals = await ReadOptionalAsync<WireApprovals>(
            GitLabRequest.Get($"projects/{ProjectId}/merge_requests/{iid}/approvals"),
            cancellationToken);
        WireApprovalState? state = await ReadOptionalAsync<WireApprovalState>(
            GitLabRequest.Get($"projects/{ProjectId}/merge_requests/{iid}/approval_state"),
            cancellationToken);
        GitLabApprovals? combined = ApprovalCalculator.Combine(approvals, state);
        return combined is null ? null : combined with
        {
            HasApproverList = approvals?.ApprovedBy is { } users && users.All(entry => entry.User is { Id: > 0 })
        };
    }

    public Task ApproveAsync(long iid, string headSha, CancellationToken cancellationToken) =>
        _api.ExecuteAsync(
            GitLabRequest.Post($"projects/{ProjectId}/merge_requests/{iid}/approve", new { Sha = headSha }),
            cancellationToken);

    public Task UnapproveAsync(long iid, CancellationToken cancellationToken) =>
        _api.ExecuteAsync(
            GitLabRequest.Post($"projects/{ProjectId}/merge_requests/{iid}/unapprove", new { }),
            cancellationToken);

    public Task<GitLabMergeRequest> MergeAsync(
        long iid,
        string headSha,
        bool deleteSourceBranch,
        CancellationToken cancellationToken) =>
        _api.SendAsync<GitLabMergeRequest>(
            GitLabRequest.Put(
                $"projects/{ProjectId}/merge_requests/{iid}/merge",
                new { Sha = headSha, Squash = true, ShouldRemoveSourceBranch = deleteSourceBranch }),
            cancellationToken);

    public async Task<IReadOnlyList<GitLabPipeline>> ListPipelinesAsync(long iid, CancellationToken cancellationToken)
    {
        List<GitLabPipeline> pipelines = await _api.ListAsync<GitLabPipeline>(
            GitLabRequest.Get($"projects/{ProjectId}/merge_requests/{iid}/pipelines"),
            cancellationToken);
        return [.. pipelines.DistinctBy(pipeline => pipeline.Id).OrderByDescending(pipeline => pipeline.Id)];
    }

    public Task<GitLabPipeline> GetPipelineAsync(long pipelineId, CancellationToken cancellationToken) =>
        _api.SendAsync<GitLabPipeline>(
            GitLabRequest.Get($"projects/{ProjectId}/pipelines/{pipelineId}"),
            cancellationToken);

    public async Task<IReadOnlyList<GitLabPipelineJob>> ListPipelineJobsAsync(
        long pipelineId,
        CancellationToken cancellationToken)
    {
        List<GitLabPipelineJob> jobs = await _api.ListAsync<GitLabPipelineJob>(
            GitLabRequest.Get($"projects/{ProjectId}/pipelines/{pipelineId}/jobs"),
            cancellationToken);
        return [.. jobs.DistinctBy(job => job.Id)];
    }

    public async Task<string?> GetJobLogTailAsync(long jobId, int maxBytes, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        GitLabRequest request = GitLabRequest.Get($"projects/{ProjectId}/jobs/{jobId}/trace") with
        {
            AllowsRedirect = true
        };
        try
        {
            return await connection.SendAsync(
                request,
                (response, token) => jobLogs.ReadAsync(response, Project.BaseUrl, maxBytes, token),
                cancellationToken);
        }
        catch (GitLabException exception) when (IsNotProvided(exception))
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<string>?> GetCommitParentsAsync(string sha, CancellationToken cancellationToken)
    {
        WireCommit? commit = await _api.FindAsync<WireCommit>(
            GitLabRequest.Get($"projects/{ProjectId}/repository/commits/{sha}"),
            cancellationToken);

        // GitLab also accepts branch and tag names here. Only the exact commit is a valid answer.
        return commit is not null && commit.Id.StartsWith(sha, StringComparison.OrdinalIgnoreCase)
            ? commit.ParentIds ?? []
            : null;
    }

    public async Task<IReadOnlyList<GitLabReaction>> ListNoteReactionsAsync(
        long iid,
        long noteId,
        CancellationToken cancellationToken)
    {
        List<GitLabReaction> reactions = await _api.ListAsync<GitLabReaction>(
            GitLabRequest.Get($"projects/{ProjectId}/merge_requests/{iid}/notes/{noteId}/award_emoji"),
            cancellationToken);
        return [.. reactions.DistinctBy(reaction => reaction.Id)];
    }

    public Task<GitLabReaction> AddNoteReactionAsync(
        long iid,
        long noteId,
        string name,
        CancellationToken cancellationToken) =>
        _api.SendAsync<GitLabReaction>(
            GitLabRequest.Post(
                $"projects/{ProjectId}/merge_requests/{iid}/notes/{noteId}/award_emoji",
                new { Name = name }),
            cancellationToken);

    public Task RemoveNoteReactionAsync(
        long iid,
        long noteId,
        long reactionId,
        CancellationToken cancellationToken) =>
        _api.ExecuteAsync(
            GitLabRequest.Delete(
                $"projects/{ProjectId}/merge_requests/{iid}/notes/{noteId}/award_emoji/{reactionId}"),
            cancellationToken);

    /// <summary>Reads one time window. Returns where the next window starts, or null when everything was read.</summary>
    private async Task<DateTimeOffset?> ReadWindowAsync(
        GitLabRequest request,
        DateTimeOffset? windowStart,
        Dictionary<long, GitLabMergeRequest> found,
        CancellationToken cancellationToken)
    {
        GitLabRequest window = windowStart is { } start
            ? request.WithQuery("updated_after", FormatTime(start))
            : request;
        await foreach (IReadOnlyList<GitLabMergeRequest> page
            in _api.PagesAsync<GitLabMergeRequest>(window, cancellationToken))
        {
            foreach (GitLabMergeRequest mergeRequest in page)
            {
                found[mergeRequest.Iid] = HideUncheckedConflicts(mergeRequest);
            }

            // More than a page of updates in the same millisecond cannot move the window, so those use page numbers.
            if (page.Count >= PageNavigator.PageSize && (windowStart is null || page[^1].UpdatedAt > windowStart))
            {
                return page[^1].UpdatedAt;
            }
        }

        return null;
    }

    private async Task<T?> ReadOptionalAsync<T>(GitLabRequest request, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return await _api.SendAsync<T>(request, cancellationToken);
        }
        catch (GitLabException exception) when (IsNotProvided(exception))
        {
            return null;
        }
    }

    /// <summary>True when the GitLab edition or the bot's role does not provide the data.</summary>
    private static bool IsNotProvided(GitLabException exception) =>
        exception.Failure is GitLabFailure.Forbidden or GitLabFailure.NotFound;

    /// <summary>GitLab reports no conflicts until it has tested the merge, so the flag means nothing before that.</summary>
    private static GitLabMergeRequest HideUncheckedConflicts(GitLabMergeRequest mergeRequest) =>
        mergeRequest.DetailedMergeStatus is "unchecked" or "checking" or "preparing"
            ? mergeRequest with { HasConflicts = null }
            : mergeRequest;

    /// <summary>Keeps scheme, host, port and path. A query string or user info can hold a shared secret.</summary>
    private static string RemovePrivateParts(string? url) => Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed)
        ? parsed.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped)
        : "(unreadable URL)";

    private static string FormatTime(DateTimeOffset time) =>
        time.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}

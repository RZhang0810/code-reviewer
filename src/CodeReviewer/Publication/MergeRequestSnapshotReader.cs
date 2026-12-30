using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Review;

namespace CodeReviewer.Publication;

internal sealed class MergeRequestSnapshotReader(
    IGitLabClientFactory clients,
    IRevisionReader revisions,
    ICiEvaluator ci,
    TimeProvider clock,
    ILogger<MergeRequestSnapshotReader> logger)
{
    public const string ApprovalsName = "approvals";

    private const string DiscussionsName = "open discussions";
    private const string SettingsName = "project merge settings";
    private const string ConflictsName = "conflicts";
    private const int MaximumReads = 3;

    /// <summary>Reading a merge request makes GitLab start its own check, which usually finishes within seconds.</summary>
    private static readonly TimeSpan SettleWait = TimeSpan.FromSeconds(2);

    /// <summary>Fails only when the merge request itself cannot be read. Every other gap is listed in the snapshot.</summary>
    public async Task<MergeRequestFacts> ReadFactsAsync(
        ProjectContext project,
        long iid,
        CancellationToken cancellationToken)
    {
        (GitLabMergeRequest mergeRequest, RevisionIdentity? revision) =
            await ReadSettledAsync(project, iid, cancellationToken);
        IGitLabClient client = clients.Create(project);

        // These three reads are the only parallel ones, so the number of requests stays bounded.
        Task<GitLabProject?> settingsTask = TryReadAsync<GitLabProject>(
            async () => await client.GetProjectAsync(cancellationToken), project, iid, SettingsName);
        Task<GitLabApprovals?> approvalsTask = TryReadAsync(
            () => client.GetApprovalsAsync(iid, cancellationToken), project, iid, ApprovalsName);
        Task<IReadOnlyList<GitLabDiscussion>?> discussionsTask = TryReadAsync<IReadOnlyList<GitLabDiscussion>>(
            async () => await client.ListDiscussionsAsync(iid, cancellationToken), project, iid, DiscussionsName);
        await Task.WhenAll(settingsTask, approvalsTask, discussionsTask);

        GitLabProject? settings = await settingsTask;
        GitLabApprovals? approvals = await approvalsTask;
        IReadOnlyList<GitLabDiscussion>? discussions = await discussionsTask;
        CiSnapshot pipeline = await ReadPipelineAsync(client, mergeRequest, revision, settings, cancellationToken);
        bool? hasConflicts = ReadConflicts(mergeRequest);

        MergeRequestSnapshot snapshot = new()
        {
            State = mergeRequest.State,
            Revision = revision,
            Draft = mergeRequest.Draft,
            HasConflicts = hasConflicts,
            DetailedMergeStatus = mergeRequest.DetailedMergeStatus ?? "not reported",
            Ci = pipeline,
            Approvals = ToSnapshot(approvals),
            OpenDiscussions = discussions?.Count(discussion => discussion.IsUnresolved) ?? 0,
            DiscussionsMustBeResolved = settings?.OnlyAllowMergeIfAllDiscussionsAreResolved ?? false,
            Unavailable = ListMissing(settings, approvals, discussions, hasConflicts, mergeRequest),
            ReadAt = clock.GetUtcNow()
        };

        // GitLab marks a reply to a resolved thread as resolved by its author until someone reopens the thread.
        MergeRequestKey key = new(project.Key.InstanceKey, project.Key.ProjectId, iid);
        long botUserId = project.Bot.UserId;
        HashSet<string> resolvedByPeople = (discussions ?? [])
            .Where(thread => FindingEvidence.ReadResolution(thread, botUserId) == ThreadResolution.ByPerson)
            .Where(thread => !thread.Notes.Any(note => !note.System
                && note.Author?.Id == botUserId
                && note.ResolvedBy?.Id == botUserId
                && PublicationMarker.IsFindingReply(note.Body, key)))
            .Select(thread => thread.Id)
            .ToHashSet(StringComparer.Ordinal);
        bool? approvedByBot = approvals is { HasApproverList: true }
            ? approvals.ApprovedBy.Any(user => user.Id == botUserId)
            : null;
        return new MergeRequestFacts(snapshot, mergeRequest, settings, resolvedByPeople, approvedByBot);
    }

    /// <summary>
    /// Reads again for a short time while GitLab checks mergeability. Otherwise each refresh could show "checking" and
    /// the next one the real status, which would edit the summary for no reason.
    /// </summary>
    private async Task<(GitLabMergeRequest MergeRequest, RevisionIdentity? Revision)> ReadSettledAsync(
        ProjectContext project,
        long iid,
        CancellationToken cancellationToken)
    {
        for (int read = 1; ; read++)
        {
            (GitLabMergeRequest mergeRequest, RevisionIdentity? revision) =
                await revisions.ReadAsync(project, iid, cancellationToken);
            if (read >= MaximumReads || !mergeRequest.IsOpen || !IsChecking(mergeRequest))
            {
                return (mergeRequest, revision);
            }

            await Task.Delay(SettleWait, clock, cancellationToken);
        }
    }

    private async Task<T?> TryReadAsync<T>(Func<Task<T?>> read, ProjectContext project, long iid, string name)
        where T : class
    {
        try
        {
            return await read();
        }
        catch (GitLabException exception)
        {
            logger.LogWarning(
                "Could not read {Name} of {Project}!{Iid} ({Failure}): {Reason}",
                name,
                project.Alias,
                iid,
                exception.Failure,
                exception.Message);
            return null;
        }
    }

    private async Task<CiSnapshot> ReadPipelineAsync(
        IGitLabClient client,
        GitLabMergeRequest mergeRequest,
        RevisionIdentity? revision,
        GitLabProject? settings,
        CancellationToken cancellationToken)
    {
        if (revision is null || settings is null)
        {
            string detail = revision is null
                ? "The pipeline cannot be matched because the current revision is unknown."
                : "The pipeline cannot be judged because the project's merge settings are unknown.";
            return new CiSnapshot(CiState.Unknown, detail, null, null, []);
        }

        return await ci.EvaluateAsync(client, mergeRequest, revision, settings, cancellationToken);
    }

    private static bool IsChecking(GitLabMergeRequest mergeRequest) =>
        mergeRequest.DetailedMergeStatus is "checking" or "unchecked" or "preparing" or "approvals_syncing";

    /// <summary>GitLab reports <c>has_conflicts</c> as false until its check has finished, so that value means nothing before.</summary>
    private static bool? ReadConflicts(GitLabMergeRequest mergeRequest) => mergeRequest.DetailedMergeStatus switch
    {
        "conflict" => true,
        "checking" or "unchecked" or "preparing" => null,
        _ => mergeRequest.HasConflicts
    };

    /// <summary>
    /// Without rules the count of missing approvals is not authoritative. Community Edition also reports
    /// <c>approved</c> as false when nobody approved, although it cannot require approvals.
    /// </summary>
    private static ApprovalSnapshot ToSnapshot(GitLabApprovals? approvals)
    {
        if (approvals is null)
        {
            return new ApprovalSnapshot(false, false, 0, 0, []);
        }

        bool satisfied = approvals.RulesAvailable
            ? approvals.ApprovalsLeft <= 0
            : approvals.Approved || approvals is { ApprovalsRequired: 0, ApprovalsLeft: 0 };
        return new ApprovalSnapshot(
            true,
            satisfied,
            approvals.ApprovalsRequired,
            approvals.ApprovalsLeft,
            [.. approvals.ApprovedBy.Select(user => user.Username).Order(StringComparer.Ordinal)]);
    }

    private static IReadOnlyList<string> ListMissing(
        GitLabProject? settings,
        GitLabApprovals? approvals,
        IReadOnlyList<GitLabDiscussion>? discussions,
        bool? hasConflicts,
        GitLabMergeRequest mergeRequest)
    {
        List<string> missing = [];
        if (settings is null)
        {
            missing.Add(SettingsName);
        }

        if (approvals is null)
        {
            missing.Add(ApprovalsName);
        }

        if (discussions is null)
        {
            missing.Add(DiscussionsName);
        }

        if (hasConflicts is null && !IsChecking(mergeRequest))
        {
            missing.Add(ConflictsName);
        }

        return missing;
    }
}

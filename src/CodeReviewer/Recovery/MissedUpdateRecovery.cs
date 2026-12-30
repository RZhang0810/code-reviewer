using System.Collections.Concurrent;
using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;

namespace CodeReviewer.Recovery;

/// <summary>
/// Finds what no webhook reported: comments that mention the bot, and closed merge requests that were opened again.
/// Comments only go to the inbox. The command processor authorizes, checks and interprets them like delivered ones.
/// </summary>
internal sealed class MissedUpdateRecovery(
    IGitLabClientFactory clients,
    ITrackingStore tracking,
    IInboxStore inbox,
    InboxSignal signal,
    ProblemLog problems,
    ILogger<MissedUpdateRecovery> logger)
{
    private const int Concurrency = 3;

    // Covers updates saved while the list was read, and comments shortly after another update, for which GitLab may
    // leave the update time of the merge request unchanged.
    private static readonly TimeSpan Overlap = TimeSpan.FromMinutes(10);

    /// <summary>Reads everything updated since the saved cursor and then moves the cursor forward.</summary>
    public async Task RecoverAsync(ProjectContext project, CancellationToken cancellationToken)
    {
        DateTimeOffset cutover = await tracking.GetProjectCutoverAsync(project.Key, cancellationToken);
        DateTimeOffset cursor = await tracking.GetCursorAsync(project.Key, cancellationToken) ?? cutover;
        DateTimeOffset since = cursor - Overlap;
        DateTimeOffset notesSince = since > cutover ? since : cutover;

        IGitLabClient client = clients.Create(project);
        IReadOnlyList<GitLabMergeRequest> updated = await client.ListMergeRequestsAsync(null, since, cancellationToken);
        ConcurrentBag<long> failed = [];
        ParallelOptions options = new() { MaxDegreeOfParallelism = Concurrency, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(updated, options, async (mergeRequest, token) =>
        {
            if (!await TryRecoverAsync(client, mergeRequest, notesSince, token))
            {
                failed.Add(mergeRequest.Iid);
            }
        });

        // Earlier comments of a failed merge request are only found again from the old cursor, so it must not move.
        // GitLab's own update times are used, so a wrong local clock cannot skip anything.
        if (failed.IsEmpty && updated.Count > 0)
        {
            await tracking.AdvanceCursorAsync(
                project.Key,
                updated.Max(mergeRequest => mergeRequest.UpdatedAt),
                cancellationToken);
        }
    }

    private async Task<bool> TryRecoverAsync(
        IGitLabClient client,
        GitLabMergeRequest mergeRequest,
        DateTimeOffset notesSince,
        CancellationToken cancellationToken)
    {
        long iid = mergeRequest.Iid;
        string subject = $"!{iid} missed updates";
        try
        {
            if (mergeRequest.IsOpen)
            {
                await TrackReopenedAsync(client.Project, iid, cancellationToken);
            }

            foreach (GitLabNote note in await client.ListNotesAsync(iid, notesSince, cancellationToken))
            {
                if (IsPossibleCommand(client.Project, note, notesSince))
                {
                    await StoreAsync(client.Project, iid, note, cancellationToken);
                }
            }

            problems.Clear(client.Project, subject);
            return true;
        }
        catch (GitLabException exception) when (exception.Failure == GitLabFailure.NotFound)
        {
            // The merge request was deleted after it was listed.
            return true;
        }
        catch (Exception exception)
            when (!cancellationToken.IsCancellationRequested && !ReconcileFailure.AffectsWholeProject(exception))
        {
            problems.Report(client.Project, subject, exception);
            return false;
        }
    }

    /// <summary>Tracking lists only open merge requests, so a closed one has to return to it here.</summary>
    private async Task TrackReopenedAsync(ProjectContext project, long iid, CancellationToken cancellationToken)
    {
        MergeRequestKey key = new(project.Key.InstanceKey, project.Key.ProjectId, iid);
        if (await tracking.GetAsync(key, cancellationToken) is { Closed: true })
        {
            await tracking.TrackAsync(key, cancellationToken);
            logger.LogInformation("{Project} !{Iid}: reopened and tracked again.", project.Alias, iid);
        }
    }

    private async Task StoreAsync(
        ProjectContext project,
        long iid,
        GitLabNote note,
        CancellationToken cancellationToken)
    {
        if (note.Author is null || await inbox.IsCommandKnownAsync(project.Key, note.Id, cancellationToken))
        {
            return;
        }

        NewInboxEntry entry = new(
            project.Key,
            $"reconcile:note:{note.Id}",
            InboxKind.Command,
            iid,
            note.Id,
            note.Author.Id,
            PipelineId: null,
            CommitSha: null,
            note.CreatedAt);
        if (await inbox.AcceptAsync(entry, cancellationToken) == InboxAcceptance.Accepted)
        {
            logger.LogInformation("{Project} !{Iid}: found a mention that no webhook delivered.", project.Alias, iid);
            signal.Notify();
        }
    }

    /// <summary>A cheap filter. A mention anywhere in the text is enough to let the command processor decide.</summary>
    private static bool IsPossibleCommand(ProjectContext project, GitLabNote note, DateTimeOffset notesSince)
    {
        BotIdentity bot = project.Bot;
        if (note.System || note.Internal || note.CreatedAt < notesSince)
        {
            return false;
        }

        if (note.Author is null || note.Author.Bot || note.Author.Id == bot.UserId)
        {
            return false;
        }

        string? alias = project.Settings.TextAlias;
        return note.Body.Contains($"@{bot.Username}", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(alias) && note.Body.Contains(alias.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}

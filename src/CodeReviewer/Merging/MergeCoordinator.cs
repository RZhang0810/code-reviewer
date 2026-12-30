using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;
using CodeReviewer.Publication;

namespace CodeReviewer.Merging;

/// <summary>
/// Takes an approved merge request through the fixed checks, the final check in a new session and the fixed checks
/// again, and then asks GitLab to merge exactly the approved commit. The attempt is saved before the request, so a lost
/// response is settled by reading the merge request and never by guessing.
/// </summary>
internal sealed class MergeCoordinator(
    IGitLabClientFactory clients,
    SummaryPublisher summary,
    MergeRequestLocks locks,
    MergeStore store,
    MergeStatusBoard board,
    MergeQueue queue,
    FinalCheck finalCheck,
    IJobStore jobs,
    TimeProvider time,
    ILogger<MergeCoordinator> logger)
{
    /// <summary>How often a check starts over at once because the merge request kept changing. Then the next cycle decides.</summary>
    private const int MaximumRestarts = 3;

    /// <summary>A clear answer counts for this long, for example while GitLab limits requests.</summary>
    private static readonly TimeSpan ClearFor = TimeSpan.FromMinutes(10);

    /// <summary>GitLab may still be working on a request whose response was lost.</summary>
    private static readonly TimeSpan SettleTime = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(30);

    /// <summary>An objection such as "not before Friday" can end without any change on the merge request.</summary>
    private static readonly TimeSpan RepeatObjection = TimeSpan.FromHours(6);

    private static readonly MergeStatus Running = new("final check running");
    private static readonly MergeStatus Merging = new("merging");

    // Only the worker uses it, one merge request at a time.
    private readonly Dictionary<MergeRequestKey, int> _restarts = [];

    /// <summary>Returns true when the merge request was merged just now.</summary>
    public async Task<bool> ProcessAsync(ProjectContext project, MergeRequestKey key, CancellationToken cancellationToken)
    {
        if (!project.Settings.AutoMerge)
        {
            return false;
        }

        Look look;
        using (await locks.AcquireAsync(key, cancellationToken))
        {
            look = await LookAsync(project, key, cancellationToken);
        }

        if (look.Record is not { } record || look.Subject is not { } subject)
        {
            await ShowAsync(project, key, look, cancellationToken);
            return false;
        }

        if (record.State != MergeState.Checked)
        {
            await ShowAsync(project, key, look with { Status = Running }, cancellationToken);
            record = await CheckAsync(key, look.Input, subject, record, cancellationToken);
        }

        (MergeStatus? status, bool merged) = (null, false);
        using (await locks.AcquireAsync(key, cancellationToken))
        {
            (status, merged) = await FinishAsync(project, key, record, cancellationToken);
        }

        if (!merged)
        {
            await ShowAsync(project, key, look with { Status = status }, cancellationToken);
        }

        return merged;
    }

    /// <summary>
    /// Stops the merge that would follow the current review. Returns false when there is nothing to stop. A new review
    /// can lead to a merge again.
    /// </summary>
    /// <param name="noteId">The comment that asks for it. It cannot stop a review that was requested later.</param>
    public async Task<bool> CancelAsync(
        ProjectContext project,
        MergeRequestKey key,
        long noteId,
        CancellationToken cancellationToken)
    {
        if (!project.Settings.AutoMerge)
        {
            return false;
        }

        Look look;
        using (await locks.AcquireAsync(key, cancellationToken))
        {
            MergeInput input = await summary.ReadMergeInputAsync(project, key, cancellationToken);
            if (!input.Facts.Snapshot.IsOpen
                || input.Decision is not { JobId: Guid jobId, MergeEnabled: true }
                || input.Facts.Snapshot.Revision is not { } revision
                || await jobs.GetAsync(jobId, cancellationToken) is not { } job
                || job.NoteId > noteId)
            {
                return false;
            }

            MergeRecord record = new(jobId, revision, string.Empty, MergeState.Cancelled, time.GetUtcNow());
            await store.SaveAsync(key, record, cancellationToken);
            look = new Look(input, Describe(record));
        }

        await ShowAsync(project, key, look, cancellationToken);
        return true;
    }

    /// <summary>
    /// Runs the fixed checks. Without a hold it returns a record: a clear one that still counts, or a new one that
    /// needs the final check. The caller holds the lock of the merge request.
    /// </summary>
    private async Task<Look> LookAsync(ProjectContext project, MergeRequestKey key, CancellationToken cancellationToken)
    {
        (MergeInput input, MergeSubject subject) = await ReadAsync(project, key, cancellationToken);
        MergeRecord? saved = await store.GetAsync(key, cancellationToken);
        if (saved is not null && saved.JobId != input.Decision.JobId)
        {
            saved = null;
        }

        if (!input.Facts.Snapshot.IsOpen)
        {
            return new Look(input, null);
        }

        TimeSpan age = time.GetUtcNow() - (saved?.At ?? DateTimeOffset.MinValue);
        if (saved?.State == MergeState.Cancelled)
        {
            return new Look(input, Describe(saved));
        }

        if (saved?.State == MergeState.Merging && age < SettleTime)
        {
            return new Look(input, Merging);
        }

        if (MergeGate.FindHold(input) is { } hold)
        {
            return new Look(input, Hold(hold));
        }

        if (subject.IsTooLong)
        {
            return new Look(input, Hold("the conversation is too long for the final check"));
        }

        bool unchanged = saved?.Fingerprint == subject.Fingerprint;
        if (unchanged && saved is { State: MergeState.Checked } && age < ClearFor)
        {
            return new Look(input, null, subject, saved);
        }

        TimeSpan? pause = saved?.State switch
        {
            MergeState.Objected => RepeatObjection,
            MergeState.Unanswered or MergeState.Refused => RetryAfterFailure,
            _ => null
        };
        if (unchanged && saved is not null && age < pause)
        {
            return new Look(input, Describe(saved));
        }

        MergeRecord open = new(
            input.Decision.JobId!.Value,
            input.Facts.Snapshot.Revision!,
            subject.Fingerprint,
            MergeState.Unanswered,
            time.GetUtcNow());
        return new Look(input, null, subject, open);
    }

    /// <summary>Runs without the lock, because it takes a while and must not hold up reviews or commands.</summary>
    private async Task<MergeRecord> CheckAsync(
        MergeRequestKey key,
        MergeInput input,
        MergeSubject subject,
        MergeRecord open,
        CancellationToken cancellationToken)
    {
        if (await finalCheck.RunAsync(key, input.Facts, subject, cancellationToken) is not (var answer, var agent))
        {
            return open with { At = time.GetUtcNow() };
        }

        if (answer.Clear == true)
        {
            return open with { State = MergeState.Checked, Agent = agent, At = time.GetUtcNow() };
        }

        ObjectionKind kind = answer.Objection ?? ObjectionKind.Other;
        logger.LogInformation("{MergeRequest}: the final check by {Agent} objects ({Kind}): {Reason}", key, agent, kind, answer.Reason);
        return open with
        {
            State = MergeState.Objected,
            Agent = agent,
            At = time.GetUtcNow(),
            Reason = FinalCheckAnswer.Describe(kind),
            NoteId = subject.FindPublicNote(answer.NoteId)
        };
    }

    /// <summary>
    /// Reads everything again, because minutes can have passed, and merges when nothing changed. The caller holds the
    /// lock of the merge request.
    /// </summary>
    private async Task<(MergeStatus? Status, bool Merged)> FinishAsync(
        ProjectContext project,
        MergeRequestKey key,
        MergeRecord record,
        CancellationToken cancellationToken)
    {
        (MergeInput input, MergeSubject subject) = await ReadAsync(project, key, cancellationToken);
        MergeRecord? saved = await store.GetAsync(key, cancellationToken);
        if (saved is { State: MergeState.Cancelled } && saved.JobId == record.JobId)
        {
            return (Describe(saved), false);
        }

        if (!input.Facts.Snapshot.IsOpen)
        {
            return (null, false);
        }

        if (input.Decision.JobId != record.JobId || subject.Fingerprint != record.Fingerprint)
        {
            // The answer belongs to an older state. Start over with the new one.
            return (Restart(key), false);
        }

        _restarts.Remove(key);
        await store.SaveAsync(key, record, cancellationToken);
        if (record.State != MergeState.Checked)
        {
            return (Describe(record), false);
        }

        return MergeGate.FindHold(input) is { } hold
            ? (Hold(hold), false)
            : await MergeAsync(project, key, record, cancellationToken);
    }

    private MergeStatus Restart(MergeRequestKey key)
    {
        int restarts = _restarts.GetValueOrDefault(key) + 1;
        if (restarts > MaximumRestarts)
        {
            _restarts.Remove(key);
            return Hold("the merge request keeps changing");
        }

        _restarts[key] = restarts;
        queue.Add(key);
        return Running;
    }

    private async Task<(MergeStatus? Status, bool Merged)> MergeAsync(
        ProjectContext project,
        MergeRequestKey key,
        MergeRecord record,
        CancellationToken cancellationToken)
    {
        MergeRecord intent = record with { State = MergeState.Merging, At = time.GetUtcNow() };
        await store.SaveAsync(key, intent, cancellationToken);
        MergeRecord result;
        try
        {
            // From here on a stop of the program must not cut the request off. It has its own time limit.
            GitLabMergeRequest merged = await clients.Create(project).MergeAsync(
                key.Iid,
                record.Revision.HeadSha,
                project.Settings.DeleteSourceBranch,
                CancellationToken.None);
            if (merged.State != "merged")
            {
                return (Merging, false);
            }

            result = intent with { State = MergeState.Merged };
            logger.LogInformation(
                LogEvents.Merged,
                "{Project} !{Iid}: merged {Commit} into {Target}, squashed.",
                project.Alias,
                key.Iid,
                record.Revision.ShortHead,
                record.Revision.TargetBranch);
        }
        catch (GitLabException exception)
        {
            logger.LogWarning("{Project} !{Iid}: the merge failed: {Problem}", project.Alias, key.Iid, exception.Message);
            if (exception.Failure == GitLabFailure.Ambiguous)
            {
                // The saved intent stays. The next look finds out whether GitLab merged.
                return (Merging, false);
            }

            result = exception.IsTransient
                ? record
                : intent with { State = MergeState.Refused, Reason = DescribeRefusal(exception) };
        }

        await store.SaveAsync(key, result, CancellationToken.None);
        return (Describe(result), result.State == MergeState.Merged);
    }

    private static string DescribeRefusal(GitLabException exception) => (int?)exception.StatusCode switch
    {
        401 or 403 => "the bot may not merge",
        405 => "GitLab does not allow the merge",
        409 => "the commit changed",
        422 => "the branches could not be merged",
        _ => "GitLab refused the merge"
    };

    private async Task<(MergeInput Input, MergeSubject Subject)> ReadAsync(
        ProjectContext project,
        MergeRequestKey key,
        CancellationToken cancellationToken)
    {
        // The comments are read first. One that arrives in between is missing here but counts in the next look.
        IReadOnlyList<GitLabDiscussion> discussions =
            await clients.Create(project).ListDiscussionsAsync(key.Iid, cancellationToken);
        MergeInput input = await summary.ReadMergeInputAsync(project, key, cancellationToken);
        return (input, new MergeSubject(input.Facts, discussions, project.Bot.UserId));
    }

    /// <summary>Updates the summary only when its text changes.</summary>
    private async Task ShowAsync(ProjectContext project, MergeRequestKey key, Look look, CancellationToken cancellationToken)
    {
        if (look.Input.Facts.Snapshot.Revision is not { } revision || !board.Set(key, revision, look.Status))
        {
            return;
        }

        if (look.Status is { } status && status != Running)
        {
            logger.LogInformation(LogEvents.MergeStatus, "{Project} !{Iid}: {Status}.", project.Alias, key.Iid, status.Text);
        }

        await summary.RefreshAsync(project, key, cancellationToken, considerMerge: false);
    }

    private static MergeStatus Hold(string reason, long? noteId = null) => new($"merge on hold: {reason}", noteId);

    private static MergeStatus? Describe(MergeRecord record) => record.State switch
    {
        MergeState.Objected => Hold(record.Reason ?? FinalCheckAnswer.Describe(ObjectionKind.Other), record.NoteId),
        MergeState.Unanswered => Hold("the final check gave no answer"),
        MergeState.Refused => Hold(record.Reason ?? "GitLab refused the merge"),
        MergeState.Cancelled => new MergeStatus("automatic merge cancelled"),
        MergeState.Checked => Merging,
        _ => null
    };

    /// <param name="Status">What the summary says. Null when there is nothing to say.</param>
    /// <param name="Subject">Set together with the record when nothing holds the merge.</param>
    private sealed record Look(
        MergeInput Input,
        MergeStatus? Status,
        MergeSubject? Subject = null,
        MergeRecord? Record = null);
}

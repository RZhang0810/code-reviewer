using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;

namespace CodeReviewer.Publication;

/// <summary>Publishes each confirmed finding in one thread and reuses that thread when a later run confirms it again.</summary>
internal sealed class FindingPublisher(
    IGitLabClientFactory clients,
    IPublicationStore publications,
    IReviewStore reviews,
    RevisionGuard guard,
    FindingRenderer renderer,
    NoteDelivery delivery,
    MergeRequestLocks locks,
    ILogger<FindingPublisher> logger)
{
    /// <summary>Key of the intent that holds a finding's own thread.</summary>
    public static string ThreadKey(string issueId) => $"finding:{issueId}";

    /// <summary>Key of the only reply that one job may post in a finding's thread.</summary>
    public static string ReplyKey(string issueId, Guid jobId) => $"finding-reply:{issueId}:{jobId:N}";

    public async Task<IReadOnlyList<Finding>> PublishAsync(
        ProjectContext project,
        ReviewJob job,
        RevisionIdentity revision,
        IReadOnlyList<Finding> findings,
        CancellationToken cancellationToken)
    {
        await guard.EnsureCurrentAsync(project, job.MergeRequest, revision, cancellationToken);
        if (findings.Count == 0)
        {
            return findings;
        }

        IGitLabClient client = clients.Create(project);
        GitLabProject settings = await client.GetProjectAsync(cancellationToken);
        IReadOnlyList<GitLabDiscussion> discussions =
            await client.ListDiscussionsAsync(job.MergeRequest.Iid, cancellationToken);
        Run run = new(project, job, revision, client, settings.OnlyAllowMergeIfAllDiscussionsAreResolved, discussions);

        List<Finding> published = new(findings.Count);
        foreach (Finding finding in findings)
        {
            using IDisposable writing = await locks.AcquireAsync(job.MergeRequest, cancellationToken);
            published.Add(await PublishOneAsync(run, finding, cancellationToken));
        }

        return published;
    }

    private async Task<Finding> PublishOneAsync(Run run, Finding finding, CancellationToken cancellationToken)
    {
        if (finding.Status != FindingStatus.Open)
        {
            // Dismissed findings respect a person's decision. Uncertain ones are never published as confirmed defects.
            return finding;
        }

        string key = ThreadKey(finding.IssueId);
        PublicationMarker marker = PublicationMarker.Finding(run.MergeRequest, finding.IssueId);
        PublicationIntent? intent = await publications.GetAsync(run.MergeRequest, key, cancellationToken);
        string? discussionId = intent?.DiscussionId ?? finding.DiscussionId;
        if (discussionId is not null)
        {
            GitLabDiscussion? existing = run.FindThread(discussionId, marker);
            if (existing is not null)
            {
                if (existing.IsUnresolved || finding.LastRecheckVerdict != RecheckVerdict.StillPresent)
                {
                    await ConfirmAgainAsync(run, finding, existing, cancellationToken);
                }

                finding = finding with { LastRecheckVerdict = existing.IsUnresolved ? null : RecheckVerdict.StillPresent };
                return await SaveAsync(finding, new DeliveredNote(existing.Id, existing.Notes[0].Id));
            }

            logger.LogInformation(
                "The thread of {IssueId} on {MergeRequest} no longer exists",
                finding.IssueId,
                run.MergeRequest);
            await publications.ResetAsync(run.MergeRequest, key, cancellationToken);
        }

        if (run.ThreadsMustBeResolved && !FindingEvidence.IsBlocking(finding))
        {
            // Every thread could hold up the merge here, so the summary lists advisory findings instead.
            return await SaveAsync(finding, null);
        }

        NoteDraft draft = CreateThreadDraft(run, finding, key, marker);
        return await SaveAsync(finding, await delivery.CreateOnceAsync(draft, cancellationToken));
    }

    /// <summary>
    /// Saves the IDs at once and without cancellation. When a thread exists, later runs must know it even if this run
    /// is superseded before it finishes.
    /// </summary>
    private async Task<Finding> SaveAsync(Finding finding, DeliveredNote? note)
    {
        Finding published = finding with { DiscussionId = note?.DiscussionId, NoteId = note?.NoteId };
        await reviews.SaveFindingAsync(published, CancellationToken.None);
        return published;
    }

    private async Task ConfirmAgainAsync(
        Run run,
        Finding finding,
        GitLabDiscussion thread,
        CancellationToken cancellationToken)
    {
        // The thread may come from an earlier attempt of this same job. A recheck reports its verdict in its own reply.
        if (finding.FirstJobId == run.Job.Id || ReviewLabels.Scope(run.Job) == ReviewScopeKind.Recheck)
        {
            return;
        }

        PublicationMarker marker =
            PublicationMarker.FindingReply(run.MergeRequest, finding.IssueId, run.Job.Id, resolves: false);
        ThreadResolution resolution = FindingEvidence.ReadResolution(thread, run.Project.Bot.UserId);
        string body = renderer.RenderStillPresent(finding, run.Revision, run.Links, resolution);
        NoteDraft draft = CreateReplyDraft(
            run.Client,
            run.MergeRequest,
            thread.Id,
            ReplyKey(finding.IssueId, run.Job.Id),
            marker,
            body);
        await delivery.CreateOnceAsync(draft, cancellationToken);
    }

    /// <summary>Creates a draft for one reply in an existing thread.</summary>
    public static NoteDraft CreateReplyDraft(
        IGitLabClient client,
        MergeRequestKey mergeRequest,
        string discussionId,
        string key,
        PublicationMarker marker,
        string body) => new()
    {
        Client = client,
        MergeRequest = mergeRequest,
        Key = key,
        Kind = PublicationKind.FindingReply,
        Marker = marker,
        Body = body,
        SendAsync = async (text, token) =>
            new DeliveredNote(discussionId, (await client.ReplyAsync(mergeRequest.Iid, discussionId, text, token)).Id),
        FindAsync = async (text, token) =>
            await NoteDelivery.FindNoteAsync(client, mergeRequest, text, token) is { } note
                ? new DeliveredNote(discussionId, note.Id)
                : null
    };

    private NoteDraft CreateThreadDraft(Run run, Finding finding, string key, PublicationMarker marker)
    {
        bool standalone = false;
        return new NoteDraft
        {
            Client = run.Client,
            MergeRequest = run.MergeRequest,
            Key = key,
            Kind = PublicationKind.Finding,
            Marker = marker,
            Body = renderer.RenderFinding(finding),
            SendAsync = async (body, token) =>
            {
                if (!standalone)
                {
                    GitLabDiscussion? inline = await TryCreateInlineAsync(run, finding, body, token);
                    if (inline is not null)
                    {
                        return ToDelivered(inline);
                    }

                    standalone = true;
                }

                // Without a position in the diff the text has to name the location. The marker stays at the end.
                string located = $"{renderer.FormatLocation(finding.Location, run.Revision, run.Links)}\n\n{body}";
                return ToDelivered(await run.Client.CreateDiscussionAsync(run.MergeRequest.Iid, located, null, token));
            },
            FindAsync = async (text, token) =>
            {
                IReadOnlyList<GitLabDiscussion> discussions =
                    await run.Client.ListDiscussionsAsync(run.MergeRequest.Iid, token);
                GitLabDiscussion? found = discussions.FirstOrDefault(discussion =>
                    IsOwnThread(run.Client, run.MergeRequest, discussion, text));
                return found is null ? null : ToDelivered(found);
            }
        };
    }

    /// <summary>
    /// Returns null when only a standalone thread is possible: the location is outside the diff, or GitLab rejected
    /// the position although the revision is unchanged. Any other failure is passed on and never leads to a fallback.
    /// </summary>
    private async Task<GitLabDiscussion?> TryCreateInlineAsync(
        Run run,
        Finding finding,
        string body,
        CancellationToken cancellationToken)
    {
        NewDiffPosition? position = DiffPositionResolver.Resolve(
            await run.GetDiffsAsync(cancellationToken),
            finding.Location,
            run.Revision);
        if (position is null)
        {
            return null;
        }

        try
        {
            return await run.Client.CreateDiscussionAsync(run.MergeRequest.Iid, body, position, cancellationToken);
        }
        catch (GitLabException exception) when (exception.Failure == GitLabFailure.Invalid)
        {
            await guard.EnsureCurrentAsync(run.Project, run.MergeRequest, run.Revision, cancellationToken);
            logger.LogWarning(
                "GitLab rejected the position of {IssueId} on {MergeRequest}. A standalone thread is used: {Reason}",
                finding.IssueId,
                run.MergeRequest,
                exception.Message);
            return null;
        }
    }

    /// <summary>True when the bot started the thread and its first note ends with the marker.</summary>
    public static bool IsOwnThread(
        IGitLabClient client,
        MergeRequestKey mergeRequest,
        GitLabDiscussion discussion,
        string marker) =>
        discussion.Notes.Count > 0 && NoteDelivery.IsOwnNote(client, mergeRequest, discussion.Notes[0], marker);

    private static DeliveredNote ToDelivered(GitLabDiscussion discussion) => new(discussion.Id, discussion.Notes[0].Id);

    /// <summary>Data shared by all findings of one call. The diff is read only when a new thread needs it.</summary>
    private sealed class Run(
        ProjectContext project,
        ReviewJob job,
        RevisionIdentity revision,
        IGitLabClient client,
        bool threadsMustBeResolved,
        IReadOnlyList<GitLabDiscussion> discussions)
    {
        private IReadOnlyList<GitLabDiffFile>? _diffs;

        public ProjectContext Project { get; } = project;
        public ReviewJob Job { get; } = job;
        public MergeRequestKey MergeRequest => Job.MergeRequest;
        public RevisionIdentity Revision { get; } = revision;
        public IGitLabClient Client { get; } = client;
        public GitLabLinks Links { get; } = new(project, job.MergeRequest.Iid);
        public bool ThreadsMustBeResolved { get; } = threadsMustBeResolved;

        public GitLabDiscussion? FindThread(string discussionId, PublicationMarker marker)
        {
            GitLabDiscussion? discussion = discussions.FirstOrDefault(candidate => candidate.Id == discussionId);
            return discussion is not null && IsOwnThread(Client, MergeRequest, discussion, marker.Text)
                ? discussion
                : null;
        }

        public async Task<IReadOnlyList<GitLabDiffFile>> GetDiffsAsync(CancellationToken cancellationToken) =>
            _diffs ??= await Client.ListDiffsAsync(MergeRequest.Iid, cancellationToken);
    }
}

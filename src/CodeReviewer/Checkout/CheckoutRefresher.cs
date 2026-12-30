using CodeReviewer.Persistence;
using CodeReviewer.Secrets;

namespace CodeReviewer.Checkout;

/// <summary>
/// Creates a checkout and moves it between commits. Each merge request has its own complete repository instead of a
/// linked worktree or shared objects: removing or cleaning one checkout then cannot damage another, a person can use
/// Git in it, and reviews of different merge requests never wait for each other. The price is one fetch of the history
/// per merge request.
/// </summary>
internal sealed class CheckoutRefresher(
    GitRunner git,
    RevisionFetcher fetcher,
    WorkingTreeVerifier verifier,
    InterruptedCheckout interrupted,
    CheckoutRecords records,
    ITrackingStore tracking,
    ISecretRedactor redactor,
    ILogger<CheckoutRefresher> logger)
{
    /// <summary>Returns the pinned revision, or null when there is no finished checkout.</summary>
    public RevisionIdentity? ReadUsablePin(CheckoutLayout layout) =>
        SourceRepository.Exists(layout.SourceDirectory) && records.ReadPending(layout) is null
            ? records.ReadPin(layout)
            : null;

    /// <summary>
    /// Confirms a checkout that is already at the revision's head and completes the commits needed for the comparison.
    /// Returns false when the checkout must move first. Safe while other users read the checkout.
    /// </summary>
    public async Task<bool> TryReuseAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        CheckoutLayout layout,
        RevisionIdentity revision,
        CancellationToken cancellationToken)
    {
        RevisionIdentity? pin = ReadUsablePin(layout);
        if (pin?.HeadSha != revision.HeadSha)
        {
            return false;
        }

        await ThrowOnLocalWorkAsync(layout, cancellationToken);
        await FetchAsync(project, mergeRequest, layout, revision, cancellationToken);
        if (pin != revision)
        {
            // The same head can get another base or target branch.
            records.WritePin(layout, revision);
        }

        return true;
    }

    /// <summary>Moves the checkout to the revision's head. The caller must be its only user.</summary>
    public async Task RefreshAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        CheckoutLayout layout,
        RevisionIdentity revision,
        CancellationToken cancellationToken)
    {
        SourceRepository repository = new(layout.SourceDirectory, revision.HeadSha.Length);
        bool creationStopped = records.ReadPending(layout) is { KnownCommits.Count: 0 };
        if (creationStopped || !SourceRepository.Exists(layout.SourceDirectory))
        {
            await ThrowOnLocalWorkAsync(layout, cancellationToken);
            await CreateAsync(mergeRequest, layout, repository, cancellationToken);
        }

        await FetchAsync(project, mergeRequest, layout, revision, cancellationToken);

        // Checked after the fetch, which can take minutes, so that nothing edited meanwhile is lost.
        await ThrowOnLocalWorkAsync(layout, cancellationToken);
        await SwitchAsync(layout, repository, revision, cancellationToken);
        logger.LogInformation("Pinned the checkout of {MergeRequest} to {Commit}.", mergeRequest, revision.ShortHead);
    }

    /// <summary>
    /// Returns what a refresh or removal would lose, or null. A state that cannot be read counts as local work, because
    /// keeping the files is the safe answer.
    /// </summary>
    public async Task<string?> FindLocalWorkAsync(CheckoutLayout layout, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(layout.SourceDirectory))
        {
            return null;
        }

        try
        {
            if (records.ReadPending(layout) is { } pending)
            {
                return await interrupted.FindForeignContentAsync(
                    layout.SourceDirectory,
                    pending.KnownCommits,
                    cancellationToken);
            }

            if (!SourceRepository.Exists(layout.SourceDirectory))
            {
                bool empty = !SafeDirectory.Enumerate(layout.SourceDirectory).Any();
                return empty ? null : "The source folder holds files but no Git repository.";
            }

            string? reference = await FindReferenceAsync(layout, cancellationToken);
            return reference is null
                ? "The checkout is not at a commit that this application checked out."
                : await verifier.FindDifferenceAsync(
                    new SourceRepository(layout.SourceDirectory, reference.Length),
                    reference,
                    cancellationToken);
        }
        catch (Exception exception) when (IsLocalFailure(exception))
        {
            return DescribeUnreadable(exception);
        }
    }

    /// <summary>Returns branches, tags or a stash that a person created and that a removal would lose, or null.</summary>
    public async Task<string?> FindLocalReferencesAsync(CheckoutLayout layout, CancellationToken cancellationToken)
    {
        // A repository whose creation was interrupted cannot hold any and may not be readable yet.
        bool creationStopped = records.ReadPending(layout) is { KnownCommits.Count: 0 };
        if (creationStopped || !SourceRepository.Exists(layout.SourceDirectory))
        {
            return null;
        }

        try
        {
            // The commit ID length only selects an attribute tree here, and listing references reads no attributes.
            SourceRepository repository = new(layout.SourceDirectory, CommitId.Sha1Length);
            return await verifier.FindLocalReferencesAsync(repository, cancellationToken);
        }
        catch (Exception exception) when (IsLocalFailure(exception))
        {
            return DescribeUnreadable(exception);
        }
    }

    /// <summary>Failures of Git or the file system, as opposed to cancellation or a defect.</summary>
    public static bool IsLocalFailure(Exception exception) =>
        exception is GitCommandException or IOException or UnauthorizedAccessException;

    private async Task CreateAsync(
        MergeRequestKey mergeRequest,
        CheckoutLayout layout,
        SourceRepository repository,
        CancellationToken cancellationToken)
    {
        // Recorded first, so that an interrupted creation is still found and removed when the merge request closes.
        await tracking.SetCheckoutAsync(mergeRequest, present: true, problem: null, cancellationToken);
        records.WritePending(layout, []);
        SafeDirectory.Retire(layout);
        Directory.CreateDirectory(layout.SourceDirectory);
        await git.InitializeAsync(repository, cancellationToken);
    }

    private Task FetchAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        CheckoutLayout layout,
        RevisionIdentity revision,
        CancellationToken cancellationToken) =>
        fetcher.EnsureAvailableAsync(
            project,
            mergeRequest,
            new SourceRepository(layout.SourceDirectory, revision.HeadSha.Length),
            [revision.BaseSha, revision.StartSha, revision.HeadSha],
            cancellationToken);

    private async Task SwitchAsync(
        CheckoutLayout layout,
        SourceRepository repository,
        RevisionIdentity revision,
        CancellationToken cancellationToken)
    {
        PendingCheckout? pending = records.ReadPending(layout);
        IReadOnlyList<string> known = pending?.KnownCommits ?? await ReadCurrentAsync(layout, cancellationToken);

        // Written before any file changes and deleted only after the result is confirmed.
        records.WritePending(layout, [.. known.Append(revision.HeadSha).Distinct(StringComparer.Ordinal)]);
        if (pending is not null)
        {
            InterruptedCheckout.Discard(repository);
        }

        // Without force, Git itself refuses to overwrite a file that was edited after the last check.
        string mode = pending is null ? "--no-overwrite-ignore" : "--force";
        GitCommand checkout = new(
            repository,
            ["checkout", "--quiet", "--detach", mode, "--no-recurse-submodules", revision.HeadSha, "--"]);
        await git.RunAsync(checkout, cancellationToken);

        string? difference = await verifier.FindDifferenceAsync(repository, revision.HeadSha, cancellationToken);
        if (difference is not null)
        {
            // For example, two paths that differ only in case cannot both exist on Windows.
            throw new RevisionUnavailableException(
                $"The checkout does not match commit {revision.ShortHead}. {difference}");
        }

        records.WritePin(layout, revision);
        records.ClearPending(layout);
    }

    private async Task<IReadOnlyList<string>> ReadCurrentAsync(
        CheckoutLayout layout,
        CancellationToken cancellationToken) =>
        await FindReferenceAsync(layout, cancellationToken) is { } current ? [current] : [];

    /// <summary>
    /// The commit that the checkout should be at. Without a readable pin, HEAD is accepted when it is detached at a
    /// commit that this application fetched.
    /// </summary>
    private async Task<string?> FindReferenceAsync(CheckoutLayout layout, CancellationToken cancellationToken)
    {
        if (records.ReadPin(layout) is { } pin)
        {
            return pin.HeadSha;
        }

        string? head = SourceRepository.ReadDetachedHead(layout.SourceDirectory);
        if (head is null)
        {
            return null;
        }

        SourceRepository repository = new(layout.SourceDirectory, head.Length);
        return await fetcher.IsAvailableAsync(repository, head, cancellationToken) ? head : null;
    }

    private async Task ThrowOnLocalWorkAsync(CheckoutLayout layout, CancellationToken cancellationToken)
    {
        string? work = await FindLocalWorkAsync(layout, cancellationToken);
        if (work is not null)
        {
            throw new CheckoutConflictException($"The checkout was kept because it has local changes. {work}");
        }
    }

    private string DescribeUnreadable(Exception exception)
    {
        logger.LogWarning("A checkout could not be examined. {Reason}", redactor.Summarize(exception.Message));
        return "Its state could not be read, so local changes cannot be ruled out.";
    }
}

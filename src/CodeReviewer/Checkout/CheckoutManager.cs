using System.Collections.Concurrent;
using System.Globalization;
using CodeReviewer.Persistence;
using CodeReviewer.Secrets;

namespace CodeReviewer.Checkout;

/// <summary>Leases the pinned checkouts and records their problems.</summary>
internal sealed class CheckoutManager(
    AppPaths paths,
    CheckoutRefresher refresher,
    CheckoutRecords records,
    WorkingTreeVerifier verifier,
    ITrackingStore tracking,
    ISecretRedactor redactor,
    ILogger<CheckoutManager> logger) : ICheckoutManager
{
    private readonly ConcurrentDictionary<MergeRequestKey, CheckoutGate> _gates = new();

    public CheckoutLayout GetLayout(MergeRequestKey mergeRequest)
    {
        CheckoutLayout layout = CreateLayout(mergeRequest);
        ThrowOnLink(layout);
        PrivateStorage.CreateDirectory(paths.WorkspaceRoot);
        PrivateStorage.CreateDirectory(layout.LaunchDirectory);
        return layout;
    }

    public async Task<ICheckoutLease> AcquireAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        RevisionIdentity revision,
        CancellationToken cancellationToken)
    {
        if (project.Key != mergeRequest.Project)
        {
            throw new ArgumentException("The merge request belongs to another project.", nameof(mergeRequest));
        }

        ThrowOnInvalidRevision(revision);
        try
        {
            CheckoutLayout layout = GetLayout(mergeRequest);
            return await TryShareAsync(project, mergeRequest, layout, revision, cancellationToken)
                ?? await RefreshAsync(project, mergeRequest, layout, revision, cancellationToken);
        }
        catch (CheckoutConflictException exception)
        {
            await RecordProblemAsync(mergeRequest, exception.Message, cancellationToken);
            throw;
        }
        catch (Exception exception) when (CheckoutRefresher.IsLocalFailure(exception))
        {
            logger.LogWarning(
                "Preparing the checkout of {MergeRequest} failed. {Reason}",
                mergeRequest,
                redactor.Summarize(exception.Message));
            throw new RevisionUnavailableException("The checkout could not be prepared on this computer.", exception);
        }
    }

    public async Task<ICheckoutLease?> TryAcquireCurrentAsync(
        MergeRequestKey mergeRequest,
        CancellationToken cancellationToken)
    {
        CheckoutLayout layout = CreateLayout(mergeRequest);
        if (!Directory.Exists(layout.SourceDirectory)
            || SafeDirectory.ContainsLink(paths.WorkspaceRoot, layout.SourceDirectory))
        {
            return null;
        }

        CheckoutPass pass = await GetGate(mergeRequest).EnterAsync(exclusive: false, cancellationToken);
        CheckoutLease? lease = null;
        try
        {
            RevisionIdentity? pin = refresher.ReadUsablePin(layout);
            if (pin is null)
            {
                return null;
            }

            string? work = await refresher.FindLocalWorkAsync(layout, cancellationToken);
            if (work is not null)
            {
                await RecordProblemAsync(mergeRequest, work, cancellationToken);
                return null;
            }

            lease = new CheckoutLease(mergeRequest, pin, layout, pass);
            return lease;
        }
        finally
        {
            if (lease is null)
            {
                pass.Dispose();
            }
        }
    }

    public async Task<string?> FindChangesAsync(ICheckoutLease lease, CancellationToken cancellationToken)
    {
        string head = lease.Revision.HeadSha;
        try
        {
            SourceRepository repository = new(lease.Layout.SourceDirectory, head.Length);
            return await verifier.FindDifferenceAsync(repository, head, cancellationToken);
        }
        catch (Exception exception) when (CheckoutRefresher.IsLocalFailure(exception))
        {
            logger.LogWarning(
                "The checkout of {MergeRequest} could not be compared. {Reason}",
                lease.MergeRequest,
                redactor.Summarize(exception.Message));
            return "The checkout could not be compared with the pinned commit.";
        }
    }

    public async Task<string?> RemoveAsync(MergeRequestKey mergeRequest, CancellationToken cancellationToken)
    {
        CheckoutLayout layout = CreateLayout(mergeRequest);
        using CheckoutPass? pass = GetGate(mergeRequest).TryEnterExclusive();
        if (pass is null)
        {
            return "The checkout is still in use.";
        }

        string? problem = await RemoveIdleAsync(layout, cancellationToken);
        await tracking.SetCheckoutAsync(mergeRequest, present: problem is not null, problem, cancellationToken);
        if (problem is null)
        {
            logger.LogInformation("Removed the checkout of {MergeRequest}.", mergeRequest);
        }
        else
        {
            logger.LogWarning(
                "The checkout of {MergeRequest} in {Directory} was not removed. {Problem}",
                mergeRequest,
                layout.SourceDirectory,
                problem);
        }

        return problem;
    }

    /// <summary>Uses the checkout together with others when it is already at the right commit.</summary>
    private async Task<ICheckoutLease?> TryShareAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        CheckoutLayout layout,
        RevisionIdentity revision,
        CancellationToken cancellationToken)
    {
        CheckoutPass pass = await GetGate(mergeRequest).EnterAsync(exclusive: false, cancellationToken);
        CheckoutLease? lease = null;
        try
        {
            if (await refresher.TryReuseAsync(project, mergeRequest, layout, revision, cancellationToken))
            {
                await tracking.SetCheckoutAsync(mergeRequest, present: true, problem: null, cancellationToken);
                lease = new CheckoutLease(mergeRequest, revision, layout, pass);
            }

            return lease;
        }
        finally
        {
            if (lease is null)
            {
                pass.Dispose();
            }
        }
    }

    /// <summary>Waits until earlier users finish, moves the checkout and keeps it as a shared user.</summary>
    private async Task<ICheckoutLease> RefreshAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        CheckoutLayout layout,
        RevisionIdentity revision,
        CancellationToken cancellationToken)
    {
        CheckoutPass pass = await GetGate(mergeRequest).EnterAsync(exclusive: true, cancellationToken);
        CheckoutLease? lease = null;
        try
        {
            // Another caller may have moved the checkout to this commit during the wait.
            if (!await refresher.TryReuseAsync(project, mergeRequest, layout, revision, cancellationToken))
            {
                await refresher.RefreshAsync(project, mergeRequest, layout, revision, cancellationToken);
            }

            await tracking.SetCheckoutAsync(mergeRequest, present: true, problem: null, cancellationToken);
            pass.Downgrade();
            lease = new CheckoutLease(mergeRequest, revision, layout, pass);
            return lease;
        }
        finally
        {
            if (lease is null)
            {
                pass.Dispose();
            }
        }
    }

    private async Task<string?> RemoveIdleAsync(CheckoutLayout layout, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(layout.LaunchDirectory))
        {
            return null;
        }

        if (SafeDirectory.ContainsLink(paths.WorkspaceRoot, layout.SourceDirectory))
        {
            return "The checkout path contains a link, so nothing was deleted.";
        }

        string? work = await refresher.FindLocalWorkAsync(layout, cancellationToken)
            ?? await refresher.FindLocalReferencesAsync(layout, cancellationToken);
        if (work is not null)
        {
            return work;
        }

        try
        {
            SafeDirectory.Retire(layout);
            records.Clear(layout);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "Files of the checkout are in use by another program.";
        }
    }

    private CheckoutGate GetGate(MergeRequestKey mergeRequest) =>
        _gates.GetOrAdd(mergeRequest, _ => new CheckoutGate());

    /// <summary>Computes the paths without touching the disk. Every one is validated to stay below the workspace root.</summary>
    private CheckoutLayout CreateLayout(MergeRequestKey mergeRequest)
    {
        string projectId = mergeRequest.ProjectId.ToString(CultureInfo.InvariantCulture);
        string iid = mergeRequest.Iid.ToString(CultureInfo.InvariantCulture);
        string launch = SafeDirectory.Combine(paths.WorkspaceRoot, mergeRequest.InstanceKey, projectId, $"mr-{iid}");
        return new CheckoutLayout(launch, Path.Combine(launch, "source"), Path.Combine(launch, "evidence"));
    }

    private void ThrowOnLink(CheckoutLayout layout)
    {
        if (SafeDirectory.ContainsLink(paths.WorkspaceRoot, layout.SourceDirectory))
        {
            throw new CheckoutConflictException("The checkout path contains a link, so it was left alone.");
        }
    }

    private static void ThrowOnInvalidRevision(RevisionIdentity revision)
    {
        bool valid = CommitId.IsValid(revision.BaseSha)
            && CommitId.IsValid(revision.StartSha)
            && CommitId.IsValid(revision.HeadSha)
            && revision.BaseSha.Length == revision.HeadSha.Length
            && revision.StartSha.Length == revision.HeadSha.Length;
        if (!valid)
        {
            throw new RevisionUnavailableException("GitLab did not provide complete commit IDs for this revision.");
        }
    }

    private async Task RecordProblemAsync(
        MergeRequestKey mergeRequest,
        string problem,
        CancellationToken cancellationToken)
    {
        logger.LogWarning(
            "The checkout of {MergeRequest} in {Directory} needs attention. {Problem}",
            mergeRequest,
            CreateLayout(mergeRequest).SourceDirectory,
            problem);
        try
        {
            await tracking.SetCheckoutAsync(mergeRequest, present: true, problem, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The conflict itself matters more to the caller than this record.
            logger.LogError(exception, "The checkout problem of {MergeRequest} could not be saved.", mergeRequest);
        }
    }
}

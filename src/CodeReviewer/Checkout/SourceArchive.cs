using System.Formats.Tar;

namespace CodeReviewer.Checkout;

/// <summary>Transfers a pinned tree as a single file, without materializing the working tree on Windows.</summary>
internal sealed class SourceArchive(GitRunner git, AppPaths paths, ILogger<SourceArchive> logger)
{
    public async Task<bool> TryWriteAsync(
        ICheckoutLease lease,
        string sha,
        IReadOnlyList<string> files,
        string input,
        CancellationToken cancellationToken)
    {
        SourceRepository repository = SourceInspector.Open(lease, sha);
        using TemporaryFile index = new(paths, "index");
        string archive = Path.Combine(input, "source.tar");

        // Use an empty working tree and index for attributes, so export-ignore and filters cannot alter the
        // snapshot. Archiving the tree ID rather than a commit also disables export-subst.
        GitCommand command = new(repository,
            ["archive", "--format=tar", "--worktree-attributes", $"--output={archive}", $"{sha}^{{tree}}"])
        {
            IndexFile = index.FullPath,
            WorkTree = input
        };

        try
        {
            await git.RunAsync(command, cancellationToken);
            if (await MatchesTreeAsync(archive, files, cancellationToken))
            {
                return true;
            }
        }
        catch (Exception exception) when (exception is GitCommandException or IOException or InvalidDataException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            logger.LogDebug("Archive export failed with {ErrorType}.", exception.GetType().Name);
        }

        // In particular, checkout-index with core.symlinks=false turns link blobs into plain text.
        File.Delete(archive);
        logger.LogInformation("Using the plain file export for {MergeRequest} at {Commit}.", lease.MergeRequest, sha);
        return false;
    }

    private static async Task<bool> MatchesTreeAsync(
        string archive,
        IReadOnlyList<string> files,
        CancellationToken cancellationToken)
    {
        HashSet<string> remaining = new(files, StringComparer.Ordinal);
        await using FileStream stream = File.OpenRead(archive);
        await using TarReader reader = new(stream);
        while (await reader.GetNextEntryAsync(copyData: false, cancellationToken) is TarEntry entry)
        {
            string name = entry.Name.TrimEnd('/');
            if (name.Contains('\\') || name.Split('/').Any(segment => segment is "" or "." or ".."
                || segment.Equals(".git", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            if (entry.EntryType == TarEntryType.Directory)
            {
                continue;
            }

            if (entry.EntryType != TarEntryType.RegularFile || !remaining.Remove(entry.Name))
            {
                return false;
            }
        }

        return remaining.Count == 0;
    }
}

namespace CodeReviewer.Recovery;

/// <summary>
/// Deletes old evidence of finished jobs. Only a directory named after a job ID inside an <c>evidence</c> directory of
/// the workspace qualifies. Launch directories and checkouts are never touched.
/// </summary>
internal sealed class EvidenceCleaner(AppPaths paths, ILogger<EvidenceCleaner> logger)
{
    private const string EvidenceName = "evidence";
    private const string SourceName = "source";
    private const int DeepestLevel = 6;

    public int Prune(DateTimeOffset olderThan, CancellationToken cancellationToken)
    {
        DirectoryInfo root = new(paths.WorkspaceRoot);
        if (!root.Exists)
        {
            return 0;
        }

        // The list is complete before anything is deleted, so the enumeration never sees a half-deleted tree.
        DirectoryInfo[] candidates = [.. FindJobDirectories(root, level: 1)];
        int deleted = 0;
        foreach (DirectoryInfo job in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (OwnedFiles.IsOlderThan(job, olderThan) && TryDelete(job))
            {
                deleted++;
            }
        }

        return deleted;
    }

    private static IEnumerable<DirectoryInfo> FindJobDirectories(DirectoryInfo directory, int level)
    {
        foreach (DirectoryInfo child in directory.EnumerateDirectories("*", OwnedFiles.DirectChildren))
        {
            // A checkout can contain anything, including directories with the same names.
            if (OwnedFiles.IsLink(child) || IsNamed(child, SourceName))
            {
                continue;
            }

            if (IsNamed(directory, EvidenceName) && Guid.TryParse(child.Name, out _))
            {
                yield return child;
            }
            else if (level < DeepestLevel)
            {
                foreach (DirectoryInfo job in FindJobDirectories(child, level + 1))
                {
                    yield return job;
                }
            }
        }
    }

    private static bool IsNamed(DirectoryInfo directory, string name) =>
        string.Equals(directory.Name, name, StringComparison.OrdinalIgnoreCase);

    private bool TryDelete(DirectoryInfo directory)
    {
        try
        {
            OwnedFiles.Delete(directory);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(
                "Old evidence {Directory} could not be deleted ({Error}).",
                directory.Name,
                exception.GetType().Name);
            return false;
        }
    }
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CodeReviewer.Processes;
using CodeReviewer.Secrets;

namespace CodeReviewer.Checkout;

/// <summary>
/// Cleans up after a checkout that a crash or cancellation interrupted. Files are written byte for byte as Git stores
/// them, so a file is ours exactly when its content belongs to a commit named in the marker. Anything else is a local
/// edit and stops the cleanup.
/// </summary>
internal sealed class InterruptedCheckout(GitRunner git, WorkingTreeVerifier verifier, ISecretRedactor redactor)
{
    private const int MaxDescriptionLength = 500;

    /// <summary>Returns null when nothing on disk or in the index would be lost, otherwise what is not ours.</summary>
    public async Task<string?> FindForeignContentAsync(
        string sourceDirectory,
        IReadOnlyList<string> knownCommits,
        CancellationToken cancellationToken)
    {
        if (knownCommits.Count == 0)
        {
            // The first checkout had not written any file yet.
            string? file = ListFiles(sourceDirectory).FirstOrDefault();
            return file is null ? null : Describe(file);
        }

        SourceRepository repository = new(sourceDirectory, knownCommits[0].Length);
        string? head = await verifier.ReadHeadAsync(repository, cancellationToken);
        if (head is not null && !knownCommits.Contains(head))
        {
            return $"HEAD is at {CommitId.Shorten(head)}, which this application did not check out.";
        }

        Dictionary<string, HashSet<string>> known = await ReadKnownContentAsync(repository, knownCommits, cancellationToken);
        return await FindForeignIndexEntryAsync(repository, known, cancellationToken)
            ?? await FindForeignFileAsync(repository, known, cancellationToken);
    }

    /// <summary>Removes the verified files and the index, so that the next checkout starts from an empty folder.</summary>
    public static void Discard(SourceRepository repository)
    {
        foreach (FileSystemInfo entry in ListTopLevel(repository.Directory))
        {
            SafeDirectory.Delete(entry);
        }

        // A killed Git leaves its lock files behind, and they would stop every later command.
        foreach (string name in new[] { "index", "index.lock", "HEAD.lock" })
        {
            File.Delete(Path.Combine(repository.GitDirectory, name));
        }
    }

    private async Task<Dictionary<string, HashSet<string>>> ReadKnownContentAsync(
        SourceRepository repository,
        IReadOnlyList<string> commits,
        CancellationToken cancellationToken)
    {
        // Windows folders ignore case, so two paths of a commit can share one file.
        Dictionary<string, HashSet<string>> known = new(StringComparer.OrdinalIgnoreCase);
        foreach (string commit in commits)
        {
            GitCommand command = new(repository, ["ls-tree", "-r", "-z", "--full-tree", commit]);
            ProcessResult result = await git.RunAsync(command, cancellationToken);
            foreach (TreeEntry entry in TreeEntry.Parse(result.StandardOutput))
            {
                if (!known.TryGetValue(entry.Path, out HashSet<string>? contents))
                {
                    contents = new HashSet<string>(StringComparer.Ordinal);
                    known.Add(entry.Path, contents);
                }

                contents.Add(entry.ObjectId);
            }
        }

        return known;
    }

    private async Task<string?> FindForeignIndexEntryAsync(
        SourceRepository repository,
        Dictionary<string, HashSet<string>> known,
        CancellationToken cancellationToken)
    {
        GitCommand command = new(repository, ["ls-files", "-s", "-v", "-z"]);
        ProcessResult result = await git.RunAsync(command, cancellationToken);
        IndexEntry? foreign = IndexEntry.Parse(result.StandardOutput)
            .FirstOrDefault(entry => !IsKnown(known, entry.Path, entry.ObjectId));
        return foreign is null ? null : Describe(foreign.Path);
    }

    private async Task<string?> FindForeignFileAsync(
        SourceRepository repository,
        Dictionary<string, HashSet<string>> known,
        CancellationToken cancellationToken)
    {
        HashAlgorithmName algorithm = repository.UsesSha256 ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA1;
        foreach (string path in ListFiles(repository.Directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            FileInfo file = new(Path.Combine(repository.Directory, path));
            if (SafeDirectory.IsLink(file.Attributes))
            {
                return Describe(path);
            }

            // Git creates a file before it writes the content, so an empty one can be our own unfinished write.
            if (file.Length > 0 && !IsKnown(known, path, await HashAsync(file.FullName, algorithm, cancellationToken)))
            {
                return Describe(path);
            }
        }

        return null;
    }

    private static bool IsKnown(Dictionary<string, HashSet<string>> known, string path, string objectId) =>
        known.TryGetValue(path, out HashSet<string>? contents) && contents.Contains(objectId);

    /// <summary>Computes the ID that Git gives to this content.</summary>
    private static async Task<string> HashAsync(
        string file,
        HashAlgorithmName algorithm,
        CancellationToken cancellationToken)
    {
        await using FileStream stream = new(
            file,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using IncrementalHash hash = IncrementalHash.CreateHash(algorithm);
        string length = stream.Length.ToString(CultureInfo.InvariantCulture);
        hash.AppendData(Encoding.ASCII.GetBytes($"blob {length}\0"));

        byte[] buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            hash.AppendData(buffer, 0, read);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Lists files and links below the source folder, except the repository, with forward slashes.</summary>
    private static IEnumerable<string> ListFiles(string sourceDirectory)
    {
        Stack<FileSystemInfo> open = new(ListTopLevel(sourceDirectory));
        while (open.TryPop(out FileSystemInfo? entry))
        {
            if (entry is DirectoryInfo directory && !SafeDirectory.IsLink(directory.Attributes))
            {
                foreach (FileSystemInfo child in SafeDirectory.Enumerate(directory.FullName))
                {
                    open.Push(child);
                }
            }
            else
            {
                yield return Path.GetRelativePath(sourceDirectory, entry.FullName).Replace('\\', '/');
            }
        }
    }

    private static List<FileSystemInfo> ListTopLevel(string sourceDirectory) =>
        SafeDirectory.Enumerate(sourceDirectory)
            .Where(entry => !entry.Name.Equals(SourceRepository.GitDirectoryName, StringComparison.OrdinalIgnoreCase))
            .ToList();

    private string Describe(string path) =>
        redactor.Summarize($"{path} does not come from the interrupted checkout.", MaxDescriptionLength);
}

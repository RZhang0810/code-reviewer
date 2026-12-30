using System.Text;
using CodeReviewer.Processes;
using CodeReviewer.Secrets;

namespace CodeReviewer.Checkout;

/// <summary>
/// Reads commits through Git. Diffs are written to temporary files, because process output is decoded as text and
/// could change the bytes that line numbers depend on.
/// </summary>
internal sealed class SourceInspector(
    GitRunner git,
    RevisionFetcher fetcher,
    AppPaths paths,
    ISecretRedactor redactor,
    ILogger<SourceInspector> logger) : ISourceInspector
{
    private const string GeneratedAttribute = "linguist-generated";

    // Windows allows 32767 characters for a whole command line.
    private const int MaxPathCharacters = 16000;

    // Files that contain a zero byte this early are binary, which is also Git's own rule.
    private const int BinaryProbeLength = 8000;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // GitLab detects renames at 30 percent similarity. Comments need the same pairs of old and new paths.
    private static readonly string[] CommonDiffArguments =
    [
        "diff",
        "--no-ext-diff",
        "--no-textconv",
        "--no-color",
        "--no-relative",
        "--find-renames=30%",
        "--diff-algorithm=default",
        "--ignore-submodules=none"
    ];

    private static readonly string[] ListArguments = ["--raw", "--numstat", "-z", "--no-abbrev"];

    private static readonly string[] PatchArguments =
    [
        "--patch",
        "--unified=3",
        "--inter-hunk-context=0",
        "--default-prefix",
        "--submodule=short"
    ];

    public Task<ChangeSet> CompareAsync(
        ICheckoutLease lease,
        string fromSha,
        string toSha,
        CancellationToken cancellationToken) =>
        GuardAsync(lease, "compare the commits", async () =>
        {
            SourceRepository repository = Open(lease, fromSha, toSha);
            IReadOnlyList<RawChange> changes = await ListChangesAsync(repository, fromSha, toSha, [], cancellationToken);

            using TemporaryFile patch = CreateTemporaryFile("diff");
            await DiffAsync(repository, PatchArguments, fromSha, toSha, [], patch.FullPath, cancellationToken);
            IReadOnlyList<PatchSection> sections = await PatchReader.ReadAsync(patch.FullPath, cancellationToken);

            IReadOnlySet<string> generated = await ReadGeneratedAsync(repository, toSha, changes, cancellationToken);
            return ChangeSetBuilder.Build(fromSha, toSha, changes, sections, generated);
        });

    public Task<IReadOnlySet<string>> WritePatchAsync(
        ICheckoutLease lease,
        string fromSha,
        string toSha,
        IReadOnlyCollection<string> paths,
        string destinationFile,
        CancellationToken cancellationToken) =>
        GuardAsync<IReadOnlySet<string>>(lease, "write the patch", async () =>
        {
            SourceRepository repository = Open(lease, fromSha, toSha);
            IReadOnlyList<IReadOnlyList<string>> batches = paths.Count == 0
                ? [[]]
                : CreatePathBatches(await ListChangesAsync(repository, fromSha, toSha, [], cancellationToken), paths);

            if (Path.GetDirectoryName(Path.GetFullPath(destinationFile)) is { } folder)
            {
                Directory.CreateDirectory(folder);
            }

            await using StreamWriter destination = new(destinationFile, append: false, Utf8);
            PatchRedactor copier = new(redactor);
            HashSet<string> timedOutPaths = new(StringComparer.Ordinal);
            foreach (IReadOnlyList<string> batch in batches)
            {
                using TemporaryFile patch = CreateTemporaryFile("diff");
                await DiffAsync(repository, PatchArguments, fromSha, toSha, batch, patch.FullPath, cancellationToken);
                (int count, IReadOnlySet<int> timedOut) =
                    await copier.CopyAsync(patch.FullPath, destination, cancellationToken);
                if (timedOut.Count == 0)
                {
                    continue;
                }

                // Git quotes unusual names in headers and detects renames within the selected paths.
                IReadOnlyList<RawChange> changes = await ListChangesAsync(repository, fromSha, toSha, batch, cancellationToken);
                string[] sections = changes
                    .SelectMany(change => Enumerable.Repeat(change.NewPath, change.PatchSections))
                    .ToArray();
                if (sections.Length != count)
                {
                    throw new InvalidDataException("The redacted patch sections could not be assigned to files.");
                }

                timedOutPaths.UnionWith(timedOut.Select(index => sections[index]));
            }

            return timedOutPaths;
        });

    public async Task<bool> IsAncestorAsync(
        ProjectContext project,
        ICheckoutLease lease,
        string ancestorSha,
        CancellationToken cancellationToken)
    {
        string head = lease.Revision.HeadSha;
        if (project.Key != lease.MergeRequest.Project
            || !CommitId.IsValid(ancestorSha)
            || ancestorSha.Length != head.Length)
        {
            return false;
        }

        if (ancestorSha == head)
        {
            return true;
        }

        SourceRepository repository = new(lease.Layout.SourceDirectory, head.Length);
        try
        {
            if (!await fetcher.ExistsAsync(repository, ancestorSha, cancellationToken))
            {
                await fetcher.EnsureAvailableAsync(
                    project,
                    lease.MergeRequest,
                    repository,
                    [ancestorSha],
                    cancellationToken);
            }

            return await fetcher.IsAncestorAsync(repository, ancestorSha, head, cancellationToken);
        }
        catch (Exception exception) when (exception is GitCommandException or RevisionUnavailableException)
        {
            logger.LogWarning(
                "Ancestry of {Commit} could not be established for {MergeRequest}. {Reason}",
                CommitId.Shorten(ancestorSha),
                lease.MergeRequest,
                redactor.Summarize(exception.Message));
            return false;
        }
    }

    public Task<string?> ReadFileAsync(
        ICheckoutLease lease,
        string sha,
        string path,
        int maxBytes,
        CancellationToken cancellationToken) =>
        GuardAsync(lease, "read a file", async () =>
        {
            if (string.IsNullOrEmpty(path) || path.Contains('\0'))
            {
                return null;
            }

            SourceRepository repository = Open(lease, sha);
            GitCommand list = new(repository, ["ls-tree", "-z", "-l", "--full-tree", sha, "--", path]);
            ProcessResult listing = await git.RunAsync(list, cancellationToken);
            TreeEntry? entry = TreeEntry.Parse(listing.StandardOutput)
                .FirstOrDefault(candidate => candidate.Path == path && candidate.IsRegularFile);
            if (entry?.Size is not { } size || size > maxBytes)
            {
                return null;
            }

            GitCommand read = new(repository, ["cat-file", "blob", entry.ObjectId]);
            string content = (await git.RunAsync(read, cancellationToken)).StandardOutput.TrimStart('\uFEFF');
            return IsReadableText(content) ? content : null;
        });

    public Task<IReadOnlyList<string>> ListFilesAsync(
        ICheckoutLease lease,
        string sha,
        CancellationToken cancellationToken) =>
        GuardAsync<IReadOnlyList<string>>(lease, "list the files", async () =>
        {
            GitCommand command = new(Open(lease, sha), ["ls-tree", "-r", "-z", "--full-tree", sha]);
            ProcessResult result = await git.RunAsync(command, cancellationToken);
            return TreeEntry.Parse(result.StandardOutput)
                .Where(entry => !entry.IsSubmodule)
                .Select(entry => entry.Path)
                .ToList();
        });

    /// <summary>
    /// Fills a private index and writes its files. No filters run and links become small text files. Unlike
    /// <c>git archive</c>, this does not let attributes in the repository leave out or rewrite files.
    /// </summary>
    public Task ExportAsync(
        ICheckoutLease lease,
        string sha,
        string destinationDirectory,
        CancellationToken cancellationToken) =>
        GuardAsync(lease, "export the commit", async () =>
        {
            SourceRepository repository = Open(lease, sha);
            string destination = Path.GetFullPath(destinationDirectory);
            Directory.CreateDirectory(destination);
            if (SafeDirectory.Enumerate(destination).Any())
            {
                throw new ArgumentException("The export folder must be empty.", nameof(destinationDirectory));
            }

            using TemporaryFile index = CreateTemporaryFile("index");
            GitCommand fill = new(repository, ["read-tree", sha]) { IndexFile = index.FullPath };
            await git.RunAsync(fill, cancellationToken);

            GitCommand write = new(repository, ["checkout-index", "--all", "--force", "--quiet"])
            {
                IndexFile = index.FullPath,
                WorkTree = destination
            };
            await git.RunAsync(write, cancellationToken);
            return true;
        });

    private async Task<IReadOnlyList<RawChange>> ListChangesAsync(
        SourceRepository repository,
        string fromSha,
        string toSha,
        IReadOnlyList<string> pathspecs,
        CancellationToken cancellationToken)
    {
        using TemporaryFile list = CreateTemporaryFile("list");
        await DiffAsync(repository, ListArguments, fromSha, toSha, pathspecs, list.FullPath, cancellationToken);
        return RawChangeParser.Parse(await File.ReadAllBytesAsync(list.FullPath, cancellationToken));
    }

    private async Task DiffAsync(
        SourceRepository repository,
        IReadOnlyList<string> format,
        string fromSha,
        string toSha,
        IReadOnlyList<string> pathspecs,
        string outputFile,
        CancellationToken cancellationToken)
    {
        GitCommand command = new(
            repository,
            [.. CommonDiffArguments, .. format, $"--output={outputFile}", fromSha, toSha, "--", .. pathspecs]);
        await git.RunAsync(command, cancellationToken);
    }

    /// <summary>
    /// Selects the changed files among the requested paths. A renamed file is passed with both names, since Git would
    /// otherwise show it as a new file.
    /// </summary>
    private static List<IReadOnlyList<string>> CreatePathBatches(
        IReadOnlyList<RawChange> changes,
        IReadOnlyCollection<string> requestedPaths)
    {
        HashSet<string> requested = requestedPaths.ToHashSet(StringComparer.Ordinal);
        List<IReadOnlyList<string>> batches = [];
        List<string> batch = [];
        int length = 0;
        foreach (RawChange change in changes)
        {
            if (!requested.Contains(change.OldPath) && !requested.Contains(change.NewPath))
            {
                continue;
            }

            string[] names = change.OldPath == change.NewPath ? [change.NewPath] : [change.OldPath, change.NewPath];
            int added = names.Sum(name => name.Length + 3);
            if (batch.Count > 0 && length + added > MaxPathCharacters)
            {
                batches.Add(batch);
                batch = [];
                length = 0;
            }

            batch.AddRange(names);
            length += added;
        }

        if (batch.Count > 0)
        {
            batches.Add(batch);
        }

        return batches;
    }

    /// <summary>Reads which files the repository marks as generated. This only labels them, so a failure is not a gap.</summary>
    private async Task<IReadOnlySet<string>> ReadGeneratedAsync(
        SourceRepository repository,
        string sha,
        IReadOnlyList<RawChange> changes,
        CancellationToken cancellationToken)
    {
        HashSet<string> generated = new(StringComparer.Ordinal);
        if (changes.Count == 0)
        {
            return generated;
        }

        GitCommand command = new(repository, ["check-attr", "-z", "--stdin", GeneratedAttribute])
        {
            AttributeSource = sha,
            StandardInput = string.Concat(changes.Select(change => $"{change.NewPath}\0"))
        };
        try
        {
            // Each answer is: path NUL attribute NUL value NUL
            string[] fields = (await git.RunAsync(command, cancellationToken)).StandardOutput.Split('\0');
            for (int index = 0; index + 2 < fields.Length; index += 3)
            {
                if (fields[index + 2] is "set" or "true")
                {
                    generated.Add(fields[index]);
                }
            }
        }
        catch (GitCommandException exception)
        {
            logger.LogWarning("The generated file attribute could not be read. {Reason}", exception.Message);
        }

        return generated;
    }

    private static bool IsReadableText(string content)
    {
        ReadOnlySpan<char> start = content.AsSpan(0, Math.Min(content.Length, BinaryProbeLength));
        return !start.Contains('\0')
            && !content.StartsWith("version https://git-lfs.github.com/spec/", StringComparison.Ordinal);
    }

    private TemporaryFile CreateTemporaryFile(string extension) => new(paths, extension);

    /// <summary>Accepts only full commit IDs of this repository, so no caller can pass an option or a moving name.</summary>
    internal static SourceRepository Open(ICheckoutLease lease, params ReadOnlySpan<string> commits)
    {
        int length = lease.Revision.HeadSha.Length;
        foreach (string commit in commits)
        {
            if (!CommitId.IsValid(commit) || commit.Length != length)
            {
                throw new RevisionUnavailableException("A commit ID is not valid for this project.");
            }
        }

        return new SourceRepository(lease.Layout.SourceDirectory, length);
    }

    /// <summary>Replaces failures, whose text can hold local paths, with a neutral message and logs the details here.</summary>
    private async Task<T> GuardAsync<T>(ICheckoutLease lease, string action, Func<Task<T>> operation)
    {
        try
        {
            return await operation();
        }
        catch (Exception exception) when (exception is GitCommandException
            or InvalidDataException
            or IOException
            or UnauthorizedAccessException)
        {
            logger.LogWarning(
                "Could not {Action} for {MergeRequest}. {Reason}",
                action,
                lease.MergeRequest,
                redactor.Summarize(exception.Message));
            throw new RevisionUnavailableException($"Git could not {action} for this revision.", exception);
        }
    }
}

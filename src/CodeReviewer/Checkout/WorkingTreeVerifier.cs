using CodeReviewer.Processes;
using CodeReviewer.Secrets;

namespace CodeReviewer.Checkout;

/// <summary>Compares a checkout with a commit. Descriptions name repository paths only, never local folders.</summary>
internal sealed class WorkingTreeVerifier(GitRunner git, ISecretRedactor redactor)
{
    private const int MaxNamedChanges = 5;
    private const int MaxDescriptionLength = 500;

    /// <summary>Returns null when HEAD, the index and every file equal the commit and nothing else is in the folder.</summary>
    public async Task<string?> FindDifferenceAsync(
        SourceRepository repository,
        string expectedCommit,
        CancellationToken cancellationToken)
    {
        string? head = await ReadHeadAsync(repository, cancellationToken);
        if (head != expectedCommit)
        {
            string actual = head is null ? "at no commit" : $"at {CommitId.Shorten(head)}";
            return $"HEAD is {actual} instead of {CommitId.Shorten(expectedCommit)}.";
        }

        List<string> changes = await ListStatusAsync(repository, cancellationToken);
        changes.AddRange(await ListHiddenChangesAsync(repository, cancellationToken));
        return changes.Count == 0 ? null : Describe(changes);
    }

    /// <summary>
    /// Returns a description when the repository has branches, tags or a stash, which only a person can have created
    /// here and which would be lost with the folder.
    /// </summary>
    public async Task<string?> FindLocalReferencesAsync(SourceRepository repository, CancellationToken cancellationToken)
    {
        GitCommand command = new(repository, ["for-each-ref", "--format=%(refname)"]);
        ProcessResult result = await git.RunAsync(command, cancellationToken);
        List<string> references = result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(name => !name.StartsWith(RevisionFetcher.ReferencePrefix, StringComparison.Ordinal))
            .Select(name => $"local reference {name}")
            .ToList();
        return references.Count == 0 ? null : Describe(references);
    }

    /// <summary>Returns the current commit, or null when there is none yet.</summary>
    public async Task<string?> ReadHeadAsync(SourceRepository repository, CancellationToken cancellationToken)
    {
        GitCommand command = new(repository, ["rev-parse", "--verify", "--quiet", "HEAD^{commit}"])
        {
            ExpectedExitCodes = [0, 1]
        };
        ProcessResult result = await git.RunAsync(command, cancellationToken);
        string head = result.StandardOutput.Trim();
        return head.Length == 0 ? null : head;
    }

    private async Task<List<string>> ListStatusAsync(SourceRepository repository, CancellationToken cancellationToken)
    {
        GitCommand command = new(
            repository,
            [
                "status",
                "--porcelain=v2",
                "-z",
                "--untracked-files=all",
                "--ignored=matching",
                "--ignore-submodules=dirty",
                "--no-renames"
            ]);
        ProcessResult result = await git.RunAsync(command, cancellationToken);
        return result.StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(record => !string.IsNullOrWhiteSpace(record))
            .Select(DescribeRecord)
            .ToList();
    }

    /// <summary>
    /// Finds what <c>git status</c> leaves out: entries with a skip flag and files inside a submodule folder. The
    /// application never fills submodule folders, and looking inside them with Git would run another repository's setup.
    /// </summary>
    private async Task<List<string>> ListHiddenChangesAsync(
        SourceRepository repository,
        CancellationToken cancellationToken)
    {
        GitCommand command = new(repository, ["ls-files", "-s", "-v", "-z"]);
        ProcessResult result = await git.RunAsync(command, cancellationToken);
        List<string> changes = [];
        foreach (IndexEntry entry in IndexEntry.Parse(result.StandardOutput))
        {
            if (entry.Hidden)
            {
                changes.Add($"hidden from Git status {entry.Path}");
            }
            else if (entry.IsSubmodule && HasContent(Path.Combine(repository.Directory, entry.Path)))
            {
                changes.Add($"files in submodule folder {entry.Path}");
            }
        }

        return changes;
    }

    private static bool HasContent(string directory) =>
        Directory.Exists(directory) && SafeDirectory.Enumerate(directory).Any();

    private static string DescribeRecord(string record) => record[0] switch
    {
        '?' => $"untracked {SkipFields(record, 1)}",
        '!' => $"ignored but present {SkipFields(record, 1)}",
        'u' => $"unmerged {SkipFields(record, 10)}",
        _ => $"changed {SkipFields(record, 8)}"
    };

    /// <summary>The path follows a fixed number of fields and may itself contain spaces.</summary>
    private static string SkipFields(string record, int count)
    {
        int start = 0;
        for (int field = 0; field < count; field++)
        {
            int space = record.IndexOf(' ', start);
            if (space < 0)
            {
                return record;
            }

            start = space + 1;
        }

        return record[start..];
    }

    private string Describe(List<string> changes)
    {
        string named = string.Join(", ", changes.Take(MaxNamedChanges));
        string more = changes.Count > MaxNamedChanges ? $" and {changes.Count - MaxNamedChanges} more" : string.Empty;
        return redactor.Summarize($"{changes.Count} local change(s): {named}{more}.", MaxDescriptionLength);
    }
}

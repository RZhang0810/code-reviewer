using CodeReviewer.Checkout;
using CodeReviewer.Secrets;

namespace CodeReviewer.Diagnostics;

/// <summary>
/// The temporary directory of one diagnostics run. It is created on first use, holds exported copies of the commits
/// and is always deleted. The name prefix lets recovery find directories that a crash left behind.
/// </summary>
internal sealed class DiagnosticsWorkspace(
    string temporaryDirectory,
    ICheckoutLease lease,
    ISourceInspector inspector,
    ISecretRedactor redactor,
    ILogger logger) : IAsyncDisposable
{
    private const string DirectoryPrefix = "build-";
    private const int DeleteAttempts = 5;
    private static readonly TimeSpan DeleteRetryDelay = TimeSpan.FromSeconds(1);

    private readonly string _root = Path.Combine(
        temporaryDirectory,
        DirectoryPrefix + Guid.NewGuid().ToString("N")[..12]);
    private readonly Dictionary<string, string> _exports = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<string>> _listings = new(StringComparer.OrdinalIgnoreCase);
    private int _directoryCount;

    public string HeadSha => lease.Revision.HeadSha;
    public ICheckoutLease Lease => lease;

    public MergeRequestKey MergeRequest => lease.MergeRequest;

    /// <summary>Creates an empty directory that lives as long as this workspace.</summary>
    public string CreateDirectory(string purpose)
    {
        string directory = Path.Combine(_root, $"{purpose}{++_directoryCount}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>Exports a commit once and returns the directory. Later calls share it, so nobody may write there.</summary>
    public async Task<string> ExportAsync(string sha, CancellationToken cancellationToken)
    {
        if (_exports.TryGetValue(sha, out string? existing))
        {
            return existing;
        }

        string directory = CreateDirectory("source");
        await inspector.ExportAsync(lease, sha, directory, cancellationToken);
        _exports.Add(sha, directory);
        return directory;
    }

    public async Task<IReadOnlyList<string>> ListFilesAsync(string sha, CancellationToken cancellationToken)
    {
        if (!_listings.TryGetValue(sha, out IReadOnlyList<string>? files))
        {
            files = await inspector.ListFilesAsync(lease, sha, cancellationToken);
            _listings.Add(sha, files);
        }

        return files;
    }

    public async ValueTask DisposeAsync()
    {
        for (int attempt = 1; Directory.Exists(_root); attempt++)
        {
            try
            {
                Directory.Delete(_root, recursive: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt == DeleteAttempts)
                {
                    logger.LogWarning(
                        "Could not delete the temporary directory {Directory}: {Error}",
                        _root,
                        redactor.Summarize(exception.Message));
                    return;
                }
            }

            // Docker can hold the shared folder for a moment after its container is gone.
            await Task.Delay(DeleteRetryDelay);
            ClearReadOnlyFlags();
        }
    }

    private void ClearReadOnlyFlags()
    {
        EnumerationOptions options = new()
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        try
        {
            foreach (FileInfo file in new DirectoryInfo(_root).EnumerateFiles("*", options))
            {
                if (file.IsReadOnly)
                {
                    file.IsReadOnly = false;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next delete attempt reports what is still in the way.
        }
    }
}

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using CodeReviewer.Processes;
using CodeReviewer.Secrets;

namespace CodeReviewer.Checkout;

/// <summary>
/// Fetches exact commits with their history from the target project. This is the only class that uses the access token.
/// Each fetched commit gets its own reference, which records that the fetch completed and protects the commit from
/// pruning when a person runs Git maintenance in the checkout.
/// </summary>
internal sealed class RevisionFetcher(
    GitRunner git,
    ISecretStore secrets,
    ISecretRedactor redactor,
    TimeProvider clock,
    ILogger<RevisionFetcher> logger)
{
    /// <summary>All references that this application creates start with this.</summary>
    public const string ReferencePrefix = "refs/reviewer/";

    private const string CommitReferencePrefix = $"{ReferencePrefix}commits/";
    private const string MergeRequestReference = $"{ReferencePrefix}merge-request";

    private static readonly string[] AccessErrors =
    [
        "Authentication failed",
        "Access denied",
        "could not read Username",
        "returned error: 401",
        "returned error: 403",
        "' not found"
    ];

    private static readonly string[] MissingCommitErrors =
    [
        "not our ref",
        "unadvertised object",
        "couldn't find remote ref",
        "no such remote ref"
    ];

    // Fetches into one repository run one at a time, also when several users share the checkout.
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Makes sure that the commits and their history are in the repository. Throws
    /// <see cref="RevisionUnavailableException"/> when that is not possible.
    /// </summary>
    public async Task EnsureAvailableAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        SourceRepository repository,
        IReadOnlyCollection<string> commits,
        CancellationToken cancellationToken)
    {
        SemaphoreSlim fetchLock = _locks.GetOrAdd(repository.Directory, _ => new SemaphoreSlim(1, 1));
        await fetchLock.WaitAsync(cancellationToken);
        try
        {
            List<string> missing = await FindMissingAsync(repository, commits, cancellationToken);
            if (missing.Count == 0)
            {
                return;
            }

            GitRemote remote = CreateRemote(project);
            RemoveLeftovers(repository);

            long started = clock.GetTimestamp();
            await FetchMissingAsync(repository, remote, mergeRequest.Iid, missing, cancellationToken);
            logger.LogInformation(
                "Fetched {Count} commit(s) for {MergeRequest} in {Seconds:F1} s.",
                missing.Count,
                mergeRequest,
                clock.GetElapsedTime(started).TotalSeconds);
        }
        finally
        {
            fetchLock.Release();
        }
    }

    /// <summary>True when this application fetched the commit into the repository.</summary>
    public async Task<bool> IsAvailableAsync(
        SourceRepository repository,
        string commit,
        CancellationToken cancellationToken) =>
        (await FindMissingAsync(repository, [commit], cancellationToken)).Count == 0;

    /// <summary>True when the commit object is in the repository, whether or not it was fetched for itself.</summary>
    public async Task<bool> ExistsAsync(SourceRepository repository, string commit, CancellationToken cancellationToken)
    {
        GitCommand command = new(repository, ["rev-parse", "--verify", "--quiet", $"{commit}^{{commit}}"])
        {
            ExpectedExitCodes = [0, 1]
        };
        return (await git.RunAsync(command, cancellationToken)).ExitCode == 0;
    }

    public async Task<bool> IsAncestorAsync(
        SourceRepository repository,
        string ancestor,
        string descendant,
        CancellationToken cancellationToken)
    {
        GitCommand command = new(repository, ["merge-base", "--is-ancestor", ancestor, descendant])
        {
            ExpectedExitCodes = [0, 1]
        };
        return (await git.RunAsync(command, cancellationToken)).ExitCode == 0;
    }

    private async Task<List<string>> FindMissingAsync(
        SourceRepository repository,
        IReadOnlyCollection<string> commits,
        CancellationToken cancellationToken)
    {
        GitCommand command = new(repository, ["for-each-ref", "--format=%(refname)", CommitReferencePrefix]);
        ProcessResult result = await git.RunAsync(command, cancellationToken);
        HashSet<string> available = result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.Ordinal);
        return commits
            .Distinct(StringComparer.Ordinal)
            .Where(commit => !available.Contains(CommitReferencePrefix + commit))
            .ToList();
    }

    /// <summary>
    /// Asks for the exact commit IDs first. GitLab serves any commit that it still has, so this works for forks and
    /// after the merge request moved on. Only when the server does not offer an ID is the merge request's own reference
    /// used, and then only to look for exactly the same IDs in its history.
    /// </summary>
    private async Task FetchMissingAsync(
        SourceRepository repository,
        GitRemote remote,
        long iid,
        List<string> missing,
        CancellationToken cancellationToken)
    {
        try
        {
            IEnumerable<string> exact = missing.Select(commit => $"{commit}:{CommitReferencePrefix}{commit}");
            await FetchAsync(repository, remote, exact, cancellationToken);
            return;
        }
        catch (GitCommandException exception) when (IsMissingCommit(exception))
        {
            logger.LogInformation("GitLab did not offer an exact commit. Trying the merge request reference.");
        }
        catch (GitCommandException exception)
        {
            throw CreateFailure(exception);
        }

        string number = iid.ToString(CultureInfo.InvariantCulture);
        try
        {
            string reference = $"+refs/merge-requests/{number}/head:{MergeRequestReference}";
            await FetchAsync(repository, remote, [reference], cancellationToken);
            await AdoptReachableAsync(repository, missing, cancellationToken);
        }
        catch (GitCommandException exception)
        {
            throw CreateFailure(exception);
        }
    }

    private async Task FetchAsync(
        SourceRepository repository,
        GitRemote remote,
        IEnumerable<string> references,
        CancellationToken cancellationToken)
    {
        // All references move together or not at all, so an existing reference always means a complete history.
        GitCommand command = new(
            repository,
            [
                "fetch",
                "--quiet",
                "--atomic",
                "--no-tags",
                "--no-write-fetch-head",
                "--no-auto-maintenance",
                "--no-recurse-submodules",
                "--no-show-forced-updates",
                remote.Url,
                .. references
            ])
        {
            Remote = remote
        };
        await git.RunAsync(command, cancellationToken);
    }

    private async Task AdoptReachableAsync(
        SourceRepository repository,
        List<string> commits,
        CancellationToken cancellationToken)
    {
        foreach (string commit in commits)
        {
            if (!await ExistsAsync(repository, commit, cancellationToken)
                || !await IsAncestorAsync(repository, commit, MergeRequestReference, cancellationToken))
            {
                throw new RevisionUnavailableException(
                    $"GitLab no longer provides commit {CommitId.Shorten(commit)} of this merge request.");
            }

            GitCommand update = new(repository, ["update-ref", CommitReferencePrefix + commit, commit]);
            await git.RunAsync(update, cancellationToken);
        }
    }

    private GitRemote CreateRemote(ProjectContext project)
    {
        string? path = project.Runtime.PathWithNamespace;
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new RevisionUnavailableException("The project is not activated, so its repository address is unknown.");
        }

        string? token = secrets.TryRead(project.Settings.AccessTokenRef)?.Trim();
        if (string.IsNullOrEmpty(token))
        {
            throw new RevisionUnavailableException("The project access token is not available.");
        }

        string credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"oauth2:{token}"));
        redactor.Register(token);
        redactor.Register(credentials);
        return new GitRemote(BuildUrl(project.BaseUrl, path), $"Authorization: Basic {credentials}");
    }

    private static Uri BuildUrl(Uri baseUrl, string pathWithNamespace)
    {
        bool valid = Uri.TryCreate(baseUrl, $"{pathWithNamespace}.git", out Uri? url)
            && url.Scheme == Uri.UriSchemeHttps
            && baseUrl.IsBaseOf(url)
            && url.Query.Length == 0
            && url.Fragment.Length == 0
            && url.UserInfo.Length == 0;
        return valid && url is not null
            ? url
            : throw new RevisionUnavailableException("The project's repository address is not a valid HTTPS address.");
    }

    /// <summary>
    /// Removes what a killed fetch leaves behind. Only this application writes these references and packs, and the
    /// caller holds the fetch lock, so none of the files can be in use.
    /// </summary>
    private void RemoveLeftovers(SourceRepository repository)
    {
        string references = Path.Combine(repository.GitDirectory, "refs", "reviewer");
        string packs = Path.Combine(repository.GitDirectory, "objects", "pack");
        try
        {
            DeleteFiles(references, "*.lock", SearchOption.AllDirectories);
            DeleteFiles(packs, "tmp_*", SearchOption.TopDirectoryOnly);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Leftovers of an earlier fetch could not be removed: {Reason}", exception.GetType().Name);
        }
    }

    private static void DeleteFiles(string directory, string pattern, SearchOption depth)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (string file in Directory.GetFiles(directory, pattern, depth))
        {
            SafeDirectory.Delete(new FileInfo(file));
        }
    }

    private static bool IsMissingCommit(GitCommandException exception) => ContainsAny(exception, MissingCommitErrors);

    private static bool ContainsAny(GitCommandException exception, string[] texts) =>
        texts.Any(text => exception.Detail.Contains(text, StringComparison.OrdinalIgnoreCase));

    /// <summary>The message can reach GitLab, so Git's own text stays in the inner exception for the local log.</summary>
    private RevisionUnavailableException CreateFailure(GitCommandException exception)
    {
        logger.LogWarning("Fetching from GitLab failed. {Reason}", exception.Message);
        string message = exception switch
        {
            { TimedOut: true } => "Fetching the commits from GitLab took too long.",
            _ when IsMissingCommit(exception) => "GitLab no longer provides the exact commits of this revision.",
            _ when ContainsAny(exception, AccessErrors) => "GitLab refused Git access with the project access token.",
            _ => "The commits could not be fetched from GitLab."
        };
        return new RevisionUnavailableException(message, exception);
    }
}

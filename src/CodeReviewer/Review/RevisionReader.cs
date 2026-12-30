using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Review;

/// <summary>Reads the merge request and its newest diff version until both describe the same head commit.</summary>
internal sealed class RevisionReader(
    IGitLabClientFactory clients,
    TimeProvider time,
    ILogger<RevisionReader> logger) : IRevisionReader
{
    private const string EmptyState = "empty";

    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8)
    ];

    public async Task<(GitLabMergeRequest MergeRequest, RevisionIdentity? Revision)> ReadAsync(
        ProjectContext project,
        long iid,
        CancellationToken cancellationToken)
    {
        IGitLabClient client = clients.Create(project);
        for (int attempt = 0; ; attempt++)
        {
            GitLabMergeRequest mergeRequest = await client.GetMergeRequestAsync(iid, cancellationToken);
            IReadOnlyList<GitLabDiffVersion> versions = await client.ListDiffVersionsAsync(iid, cancellationToken);
            GitLabDiffVersion? newest = versions.MaxBy(version => version.Id);
            string? problem = FindProblem(mergeRequest, newest, attempt);
            if (problem is null && newest is not null)
            {
                return (mergeRequest, CreateRevision(mergeRequest, newest));
            }

            // GitLab computes no new diff for a closed merge request, so waiting would not help.
            if (!mergeRequest.IsOpen || attempt >= RetryDelays.Length)
            {
                logger.LogInformation(
                    "No usable revision for {Project} merge request {Iid} after {Attempts} attempts: {Problem}",
                    project.Alias,
                    iid,
                    attempt + 1,
                    problem);
                return (mergeRequest, null);
            }

            await Task.Delay(RetryDelays[attempt], time, cancellationToken);
        }
    }

    private static string? FindProblem(GitLabMergeRequest mergeRequest, GitLabDiffVersion? version, int attempt)
    {
        if (version is null)
        {
            return "GitLab has no diff version yet.";
        }

        if (!IsCommitId(version.BaseCommitSha)
            || !IsCommitId(version.StartCommitSha)
            || !IsCommitId(version.HeadCommitSha))
        {
            return "The newest diff version does not name its base, start and head commits yet.";
        }

        if (!Same(version.HeadCommitSha, mergeRequest.Sha) || !Matches(version, mergeRequest.DiffRefs))
        {
            return "The newest diff version does not match the head of the merge request yet.";
        }

        // "empty" is the initial state as well as the final state of a merge request without changes. One more look
        // tells them apart. Every other state, such as "overflow" or "without_files", only limits the files GitLab
        // shows. The commits are final, and the content is read from Git.
        return string.Equals(version.State, EmptyState, StringComparison.OrdinalIgnoreCase) && attempt == 0
            ? "GitLab reports an empty diff, which can also mean that it is still computing."
            : null;
    }

    private static RevisionIdentity CreateRevision(GitLabMergeRequest mergeRequest, GitLabDiffVersion version) => new(
        version.Id,
        version.BaseCommitSha ?? string.Empty,
        version.StartCommitSha ?? string.Empty,
        version.HeadCommitSha ?? string.Empty,
        mergeRequest.TargetBranch);

    private static bool Matches(GitLabDiffVersion version, GitLabDiffRefs? refs) =>
        refs is not null
        && Same(version.BaseCommitSha, refs.BaseSha)
        && Same(version.StartCommitSha, refs.StartSha)
        && Same(version.HeadCommitSha, refs.HeadSha);

    private static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.Ordinal);

    /// <summary>A full SHA-1 or SHA-256 commit ID.</summary>
    private static bool IsCommitId(string? value) => value is { Length: 40 or 64 } && value.All(char.IsAsciiHexDigit);
}

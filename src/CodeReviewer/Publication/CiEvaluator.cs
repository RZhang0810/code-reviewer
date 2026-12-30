using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Publication;

/// <summary>
/// Accepts a pipeline only when it provably ran for the current revision. A branch or merge request pipeline must have
/// the head commit. A merged results or merge train pipeline runs on a temporary commit that must have the head as a
/// parent.
/// </summary>
internal sealed class CiEvaluator(ILogger<CiEvaluator> logger) : ICiEvaluator
{
    private const int MaximumParentReads = 5;
    private const int MaximumListedJobs = 5;

    public async Task<CiSnapshot> EvaluateAsync(
        IGitLabClient client,
        GitLabMergeRequest mergeRequest,
        RevisionIdentity revision,
        GitLabProject project,
        CancellationToken cancellationToken)
    {
        try
        {
            GitLabPipeline[] candidates = await ListCandidatesAsync(client, mergeRequest, cancellationToken);
            (GitLabPipeline? pipeline, bool confirmed) =
                await SelectAsync(client, mergeRequest, revision, candidates, cancellationToken);
            if (pipeline is null)
            {
                return DescribeMissing(project.OnlyAllowMergeIfPipelineSucceeds ? CiPolicy.Required : client.Project.Ci);
            }

            return confirmed
                ? await DescribeAsync(client, mergeRequest, pipeline, project, cancellationToken)
                : Create(client, pipeline, CiState.Unknown, $"Pipeline #{pipeline.Id} could not be matched to the current commit.");
        }
        catch (GitLabException exception)
        {
            logger.LogWarning(
                "Pipelines of {Project}!{Iid} are not available ({Failure}): {Reason}",
                client.Project.Alias,
                mergeRequest.Iid,
                exception.Failure,
                exception.Message);
            return new CiSnapshot(CiState.Unknown, "GitLab did not provide pipeline data.", null, null, []);
        }
    }

    private static async Task<GitLabPipeline[]> ListCandidatesAsync(
        IGitLabClient client,
        GitLabMergeRequest mergeRequest,
        CancellationToken cancellationToken)
    {
        IEnumerable<GitLabPipeline> pipelines = await client.ListPipelinesAsync(mergeRequest.Iid, cancellationToken);
        if (mergeRequest.HeadPipeline is { } head)
        {
            pipelines = pipelines.Append(head);
        }

        return [.. pipelines.DistinctBy(pipeline => pipeline.Id).OrderByDescending(pipeline => pipeline.Id)];
    }

    /// <summary>
    /// Prefers merge request pipelines over branch pipelines and then the newest one, like GitLab does. An unclear
    /// newest pipeline is returned unconfirmed, because an older one may no longer be the one that counts.
    /// </summary>
    private static async Task<(GitLabPipeline? Pipeline, bool Confirmed)> SelectAsync(
        IGitLabClient client,
        GitLabMergeRequest mergeRequest,
        RevisionIdentity revision,
        IReadOnlyList<GitLabPipeline> newestFirst,
        CancellationToken cancellationToken)
    {
        string prefix = $"refs/merge-requests/{mergeRequest.Iid}/";
        int parentReads = 0;
        foreach (GitLabPipeline pipeline in newestFirst)
        {
            if (pipeline.Ref == prefix + "head" && IsHead(pipeline.Sha, revision))
            {
                return (pipeline, true);
            }

            bool temporaryCommit = pipeline.Ref == prefix + "merge" || pipeline.Ref == prefix + "train";
            if (!temporaryCommit || parentReads >= MaximumParentReads)
            {
                continue;
            }

            parentReads++;
            bool? matches = await MatchTemporaryCommitAsync(client, mergeRequest, revision, pipeline, cancellationToken);
            if (matches != false)
            {
                return (pipeline, matches == true);
            }
        }

        GitLabPipeline? branch = newestFirst.FirstOrDefault(pipeline =>
            pipeline.Ref is not null
            && pipeline.Ref == mergeRequest.SourceBranch
            && IsHead(pipeline.Sha, revision));
        return (branch, true);
    }

    /// <summary>
    /// Returns null when the association stays unclear. GitLab deletes temporary commits eventually. Then only its own
    /// head pipeline counts, and only when it is newer than the current diff, because GitLab keeps showing the old
    /// head pipeline after a push that started none.
    /// </summary>
    private static async Task<bool?> MatchTemporaryCommitAsync(
        IGitLabClient client,
        GitLabMergeRequest mergeRequest,
        RevisionIdentity revision,
        GitLabPipeline pipeline,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string>? parents = await client.GetCommitParentsAsync(pipeline.Sha, cancellationToken);
        if (parents is not null)
        {
            return parents.Any(parent => IsHead(parent, revision));
        }

        IReadOnlyList<GitLabDiffVersion> versions = await client.ListDiffVersionsAsync(mergeRequest.Iid, cancellationToken);
        GitLabDiffVersion? version = versions.FirstOrDefault(candidate => candidate.Id == revision.DiffVersionId);
        if (version is null || pipeline.CreatedAt is not DateTimeOffset created)
        {
            return null;
        }

        if (created < version.CreatedAt)
        {
            return false;
        }

        return mergeRequest.HeadPipeline?.Id == pipeline.Id ? true : null;
    }

    private static bool IsHead(string sha, RevisionIdentity revision) =>
        string.Equals(sha, revision.HeadSha, StringComparison.OrdinalIgnoreCase);

    /// <summary>Only explicit configuration makes CI optional. A missing pipeline alone never does.</summary>
    private static CiSnapshot DescribeMissing(CiPolicy policy) => policy == CiPolicy.NotRequired
        ? new CiSnapshot(CiState.NotRequired, "CI is not required for this project.", null, null, [])
        : new CiSnapshot(CiState.Missing, "No pipeline exists for the current commit.", null, null, []);

    private async Task<CiSnapshot> DescribeAsync(
        IGitLabClient client,
        GitLabMergeRequest mergeRequest,
        GitLabPipeline pipeline,
        GitLabProject project,
        CancellationToken cancellationToken)
    {
        (CiState state, string result) = Judge(pipeline.Status, project);
        IReadOnlyList<string> failedJobs = state == CiState.Failed
            ? await ListFailedJobsAsync(client, pipeline, project, cancellationToken)
            : [];

        string detail = $"{DescribeKind(mergeRequest, pipeline)} #{pipeline.Id} {result}.";
        if (failedJobs.Count > 0)
        {
            string more = failedJobs.Count > MaximumListedJobs ? $" and {failedJobs.Count - MaximumListedJobs} more" : string.Empty;
            detail += $" Failed jobs: {string.Join(", ", failedJobs.Take(MaximumListedJobs))}{more}.";
        }

        if (client.Project.Ci == CiPolicy.NotRequired)
        {
            // GitLab refuses the merge when its own setting requires the pipeline, whatever this project's policy says.
            detail += project.OnlyAllowMergeIfPipelineSucceeds
                ? " GitLab requires a successful pipeline for this project."
                : " CI is not required for this project.";
        }

        return Create(client, pipeline, state, detail) with { FailedJobs = failedJobs };
    }

    /// <summary>
    /// A pipeline that passed with warnings has the status success. A skipped pipeline checked nothing, so it counts as
    /// missing unless the GitLab project accepts it.
    /// </summary>
    private static (CiState State, string Result) Judge(string status, GitLabProject project) => status switch
    {
        "success" => (CiState.Passed, "passed"),
        "skipped" when project.AllowMergeOnSkippedPipeline == true => (CiState.Passed, "was skipped, which the project accepts"),
        "skipped" => (CiState.Missing, "was skipped, so nothing was checked"),
        "failed" => (CiState.Failed, "failed"),
        "canceled" => (CiState.Failed, "was canceled"),
        "manual" => (CiState.Pending, "waits for a manual job"),
        "scheduled" => (CiState.Pending, "waits for a delayed job"),
        "created" or "preparing" or "pending" or "waiting_for_resource" => (CiState.Pending, "has not started yet"),
        "running" or "waiting_for_callback" or "canceling" => (CiState.Pending, "is still running"),
        _ => (CiState.Unknown, "has an unrecognized status")
    };

    private static string DescribeKind(GitLabMergeRequest mergeRequest, GitLabPipeline pipeline) => pipeline.Ref switch
    {
        string name when name == mergeRequest.SourceBranch => "Branch pipeline",
        string name when name.EndsWith("/merge", StringComparison.Ordinal) => "Merged results pipeline",
        string name when name.EndsWith("/train", StringComparison.Ordinal) => "Merge train pipeline",
        _ => "Merge request pipeline"
    };

    /// <summary>Job names only explain a failure, so an unreadable list does not change the result.</summary>
    private async Task<IReadOnlyList<string>> ListFailedJobsAsync(
        IGitLabClient client,
        GitLabPipeline pipeline,
        GitLabProject project,
        CancellationToken cancellationToken)
    {
        if (!BelongsToProject(pipeline, project))
        {
            return [];
        }

        try
        {
            IReadOnlyList<GitLabPipelineJob> jobs = await client.ListPipelineJobsAsync(pipeline.Id, cancellationToken);
            return
            [
                .. jobs
                    .Where(job => job.Status == "failed" && !job.AllowFailure)
                    .Select(job => job.Name)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
            ];
        }
        catch (GitLabException exception)
        {
            logger.LogInformation(
                "Jobs of pipeline {PipelineId} in {Project} are not available ({Failure})",
                pipeline.Id,
                client.Project.Alias,
                exception.Failure);
            return [];
        }
    }

    private static CiSnapshot Create(IGitLabClient client, GitLabPipeline pipeline, CiState state, string detail)
    {
        // A pipeline of a fork lives in another project, so its address cannot be built from this project's path.
        GitLabLinks links = new(client.Project, 0);
        bool ownPipeline = pipeline.ProjectId is null || pipeline.ProjectId == client.Project.Key.ProjectId;
        string? url = ownPipeline ? links.Pipeline(pipeline.Id) : links.Trusted(pipeline.WebUrl);
        return new CiSnapshot(state, detail, pipeline.Id, url, []);
    }

    private static bool BelongsToProject(GitLabPipeline pipeline, GitLabProject project) =>
        pipeline.ProjectId is null || pipeline.ProjectId == project.Id;
}

using System.Text;
using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Publication;

namespace CodeReviewer.Review;

/// <summary>Reads optional diagnostics from an already failed pipeline of the pinned revision.</summary>
internal sealed class CiFailureReader(IGitLabClientFactory clients, ICiEvaluator ci)
{
    private const int MaximumJobs = 5;
    private const int MaximumLogBytes = 16 * 1024;

    public async Task<IReadOnlyList<CiJobFailure>> ReadAsync(
        ReviewContext context,
        GitLabMergeRequest mergeRequest,
        CancellationToken cancellationToken)
    {
        try
        {
            IGitLabClient client = clients.Create(context.Project);
            GitLabProject project = await client.GetProjectAsync(cancellationToken);
            if (project.Id != context.MergeRequest.ProjectId || mergeRequest.ProjectId != project.Id)
            {
                return [];
            }

            CiSnapshot snapshot = await ci.EvaluateAsync(client, mergeRequest, context.Revision, project, cancellationToken);
            if (snapshot.State != CiState.Failed || snapshot.PipelineId is not long id || snapshot.FailedJobs.Count == 0)
            {
                return [];
            }

            // An MR can use a fork's pipeline. The snapshot has job names but no project or job IDs.
            GitLabPipeline pipeline = await client.GetPipelineAsync(id, cancellationToken);
            if (pipeline.Id != id || pipeline.ProjectId != project.Id)
            {
                return [];
            }

            IReadOnlyList<GitLabPipelineJob> jobs = await client.ListPipelineJobsAsync(id, cancellationToken);
            List<CiJobFailure> failures = [];
            foreach (GitLabPipelineJob job in jobs.Where(job => job.Status == "failed" && !job.AllowFailure).Take(MaximumJobs))
            {
                string? log = await client.GetJobLogTailAsync(job.Id, MaximumLogBytes, cancellationToken);
                failures.Add(new CiJobFailure(
                    context.Text.Clean(job.Name),
                    context.Text.CleanOptional(job.Stage),
                    context.Text.CleanOptional(job.FailureReason),
                    LimitTail(context.Text.CleanOptional(log))));
            }

            return failures;
        }
        catch (GitLabException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return [];
        }
    }

    private static string? LimitTail(string? text)
    {
        // Redaction can expand short values. Keep the last whole UTF-8 characters within the original byte limit.
        if (text is null || Encoding.UTF8.GetByteCount(text) <= MaximumLogBytes)
        {
            return text;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(text);
        int start = bytes.Length - MaximumLogBytes;
        while ((bytes[start] & 0xC0) == 0x80)
        {
            start++;
        }

        return Encoding.UTF8.GetString(bytes.AsSpan(start));
    }
}

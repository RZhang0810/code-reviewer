using System.Collections.Concurrent;
using CodeReviewer.Checkout;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Secrets;

namespace CodeReviewer.Review;

/// <summary>
/// Keeps what active reviews are about in memory so the console can show it. Nothing depends on it, and it is empty
/// after a restart until the review is prepared again.
/// </summary>
internal sealed class ReviewFacts(ISecretRedactor redactor, TimeProvider time)
{
    private const int MaxTitleLength = 200;
    private const int MaxBranchLength = 100;

    private readonly ConcurrentDictionary<Guid, ReviewSubject> _subjects = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _retries = new();

    public void Describe(Guid jobId, GitLabMergeRequest mergeRequest, ChangeSet changes) =>
        _subjects[jobId] = new ReviewSubject(
            redactor.Summarize(mergeRequest.Title, MaxTitleLength),
            redactor.Summarize(mergeRequest.SourceBranch, MaxBranchLength),
            redactor.Summarize(mergeRequest.TargetBranch, MaxBranchLength),
            changes.Files.Count,
            changes.Files.Sum(file => file.AddedLines),
            changes.Files.Sum(file => file.RemovedLines));

    /// <summary>Null until the review was prepared.</summary>
    public ReviewSubject? Find(Guid jobId) => _subjects.GetValueOrDefault(jobId);

    /// <summary>Notes that a failed attempt waits before the next one.</summary>
    public void WaitForRetry(Guid jobId, TimeSpan delay) => _retries[jobId] = time.GetUtcNow() + delay;

    /// <summary>When the next attempt starts, or null when none is waiting.</summary>
    public DateTimeOffset? FindRetry(Guid jobId) => _retries.TryGetValue(jobId, out DateTimeOffset retry) ? retry : null;

    /// <summary>Drops a job that ended or went back to the queue.</summary>
    public void Forget(Guid jobId)
    {
        _subjects.TryRemove(jobId, out _);
        _retries.TryRemove(jobId, out _);
    }
}

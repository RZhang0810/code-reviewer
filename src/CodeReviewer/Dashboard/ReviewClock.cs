namespace CodeReviewer.Dashboard;

/// <summary>Remembers when the stages of a review began, as this window saw it. The database stores only the current stage.</summary>
internal sealed class ReviewClock
{
    private readonly Dictionary<JobStage, DateTimeOffset> _starts = [];
    private JobStage? _stage;
    private DateTimeOffset? _buildEnd;

    public void Observe(ReviewJob job, bool buildFinished, DateTimeOffset now)
    {
        if (job.Stage != _stage)
        {
            // A review that was already past its preparation when the window opened has an unknown stage start.
            if (_stage is not null)
            {
                _starts.TryAdd(job.Stage, now);
            }
            else if (job.Stage is JobStage.Pending or JobStage.Preparing)
            {
                _starts[JobStage.Preparing] = job.StartedAt ?? now;
            }

            _stage = job.Stage;
        }

        if (buildFinished)
        {
            _buildEnd ??= now;
        }
    }

    /// <summary>Time in a stage until the next one began, or until now.</summary>
    public TimeSpan? GetElapsed(JobStage stage, DateTimeOffset now)
    {
        if (!_starts.TryGetValue(stage, out DateTimeOffset start))
        {
            return null;
        }

        DateTimeOffset end = _starts
            .Where(entry => entry.Key > stage)
            .Select(entry => entry.Value)
            .DefaultIfEmpty(now)
            .Min();
        return end - start;
    }

    /// <summary>The build check starts together with the reviewing stage.</summary>
    public TimeSpan? GetBuildElapsed(DateTimeOffset now) =>
        _starts.TryGetValue(JobStage.Reviewing, out DateTimeOffset start) ? (_buildEnd ?? now) - start : null;
}

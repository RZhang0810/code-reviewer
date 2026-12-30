namespace CodeReviewer.Persistence;

/// <summary>Reads history and totals for the live overview. It never writes.</summary>
internal sealed class OverviewStore(IDatabase database)
{
    private static readonly RowMapper<ProjectActivity> Activities = new(
        "review_jobs",
        ["instance_key", "project_id"],
        reader => new ProjectActivity(
            reader.Project(),
            (int)reader.Number("reviews"),
            reader.Instant("last_review_at")));

    private static readonly RowMapper<ReviewTotals> Totals = new(
        "review_jobs",
        [],
        reader => new ReviewTotals(
            (int)reader.Number("reviews"),
            (int)reader.Number("findings"),
            (int)reader.Number("failed")));

    /// <summary>
    /// The reviews that ended last, newest first. Declined requests never ran, and a review that was restarted for new
    /// commits is represented by its replacement.
    /// </summary>
    public Task<IReadOnlyList<ReviewJob>> ListRecentAsync(int limit, CancellationToken cancellationToken) =>
        database.ListAsync(
            """
            SELECT job.*
            FROM review_jobs AS job
            WHERE job.state IN ('Completed', 'Partial', 'Failed', 'Cancelled', 'Superseded')
              AND NOT EXISTS (SELECT 1 FROM review_jobs AS replacement WHERE replacement.replaces_job_id = job.id)
            ORDER BY job.finished_at DESC, job.sequence DESC
            LIMIT $limit
            """,
            command => command.With("$limit", limit),
            ReviewJobRows.Mapper,
            cancellationToken);

    /// <summary>Projects without a published review are left out.</summary>
    public Task<IReadOnlyList<ProjectActivity>> ListProjectsAsync(CancellationToken cancellationToken) =>
        database.ListAsync(
            """
            SELECT instance_key, project_id, COUNT(*) AS reviews, MAX(finished_at) AS last_review_at
            FROM review_jobs
            WHERE state IN ('Completed', 'Partial')
            GROUP BY instance_key, project_id
            """,
            static _ => { },
            Activities,
            cancellationToken);

    public async Task<ReviewTotals> GetTotalsAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
        await database.FindAsync(
            """
            SELECT COUNT(*) FILTER (WHERE job.state IN ('Completed', 'Partial')) AS reviews,
                   COUNT(*) FILTER (WHERE job.state = 'Failed') AS failed,
                   COALESCE(SUM(json_array_length(outcome.outcome, '$.findings')), 0) AS findings
            FROM review_jobs AS job
            LEFT JOIN review_outcomes AS outcome ON outcome.job_id = job.id
            WHERE job.finished_at >= $since
            """,
            command => command.With("$since", since),
            Totals,
            cancellationToken) ?? ReviewTotals.None;

    /// <summary>When GitLab last delivered an event that was accepted. Null when none is stored.</summary>
    public async Task<DateTimeOffset?> FindLastDeliveryAsync(CancellationToken cancellationToken)
    {
        long? received = await database.FindNumberAsync(
            "SELECT MAX(received_at) FROM inbox_deliveries WHERE delivery_key NOT LIKE 'reconcile:%'",
            static _ => { },
            cancellationToken);
        return received is long milliseconds ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds) : null;
    }
}

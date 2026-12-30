namespace CodeReviewer.Persistence;

/// <summary>Resumable recheck work, separate from verification of new candidates in the same job.</summary>
internal sealed class RecheckStore(IDatabase database)
{
    private static readonly RowMapper<List<Finding>> Targets = new(
        "recheck_targets",
        ["job_id"],
        reader => reader.Json<List<Finding>>("issues"));

    private static readonly RowMapper<VerificationRecord> Records = new(
        "recheck_verifications",
        ["job_id", "batch", "is_alternate"],
        reader => reader.Json<VerificationRecord>("record"));

    public async Task<IReadOnlyList<Finding>> CaptureAsync(
        Guid jobId,
        IReadOnlyList<Finding> issues,
        CancellationToken cancellationToken)
    {
        await database.ExecuteAsync(
            "INSERT INTO recheck_targets (job_id, issues) VALUES ($job, $issues) ON CONFLICT (job_id) DO NOTHING",
            command => command.With("$job", jobId).With("$issues", StoredJson.Write(issues)),
            cancellationToken);
        return await database.FindAsync(
            "SELECT * FROM recheck_targets WHERE job_id = $job",
            command => command.With("$job", jobId),
            Targets,
            cancellationToken) ?? throw new InvalidOperationException("The recheck selection was lost.");
    }

    public Task<IReadOnlyList<VerificationRecord>> LoadAsync(Guid jobId, int batch, CancellationToken cancellationToken) =>
        database.ListAsync(
            "SELECT * FROM recheck_verifications WHERE job_id = $job AND batch = $batch",
            command => command.With("$job", jobId).With("$batch", batch),
            Records,
            cancellationToken);

    public Task SaveAsync(Guid jobId, int batch, VerificationRecord record, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            """
            INSERT INTO recheck_verifications (job_id, batch, is_alternate, record)
            VALUES ($job, $batch, $alternate, $record)
            """,
            command => command.With("$job", jobId).With("$batch", batch)
                .With("$alternate", record.IsAlternate).With("$record", StoredJson.Write(record)),
            cancellationToken);
}

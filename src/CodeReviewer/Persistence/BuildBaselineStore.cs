namespace CodeReviewer.Persistence;

/// <summary>Stores counts of diagnostic fingerprints separately from the review history and session baselines.</summary>
internal sealed class BuildBaselineStore(IDatabase database, ReviewerSettings settings, TimeProvider time)
{
    private static readonly RowMapper<Dictionary<string, int>> Counts = new(
        "build_baselines",
        ["cache_key"],
        reader => StoredJson.Read<Dictionary<string, int>>(reader.GetString(1)));

    public Task<Dictionary<string, int>?> FindAsync(string key, CancellationToken cancellationToken) =>
        database.FindAsync(
            "SELECT cache_key, counts FROM build_baselines WHERE cache_key = $key AND built_at >= $limit",
            command => command.With("$key", key).With("$limit", time.GetUtcNow().AddDays(-settings.Retention.EvidenceDays)),
            Counts,
            cancellationToken);

    public Task SaveAsync(string key, IReadOnlyDictionary<string, int> counts, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            """
            INSERT OR REPLACE INTO build_baselines (cache_key, counts, built_at)
            VALUES ($key, $counts, $now)
            """,
            command => command.With("$key", key).With("$counts", StoredJson.Write(counts)).With("$now", time.GetUtcNow()),
            cancellationToken);

    public Task<int> PruneAsync(DateTimeOffset olderThan, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            "DELETE FROM build_baselines WHERE built_at < $limit",
            command => command.With("$limit", olderThan),
            cancellationToken);
}

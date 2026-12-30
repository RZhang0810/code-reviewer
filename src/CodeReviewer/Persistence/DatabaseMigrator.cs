using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

/// <summary>Brings a database to the schema of this build.</summary>
internal static class DatabaseMigrator
{
    /// <summary>
    /// Applies pending migrations in one transaction. The write lock is taken before the applied list is read, so a
    /// service and a console command that start together cannot run the same migration twice.
    /// </summary>
    public static async Task ApplyAsync(
        SqliteConnection connection,
        TimeProvider time,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<DatabaseMigration> migrations = DatabaseMigration.LoadAll();
        await using SqliteTransaction transaction = connection.BeginTransaction(deferred: false);
        IReadOnlyDictionary<string, string> applied = await ReadAppliedAsync(connection, cancellationToken);
        RejectUnknown(migrations, applied);

        foreach (DatabaseMigration migration in migrations)
        {
            if (applied.TryGetValue(migration.Name, out string? checksum))
            {
                RejectChanged(migration, checksum);
                continue;
            }

            await RunAsync(connection, migration, time.GetUtcNow(), cancellationToken);
            logger.LogInformation("Applied database migration {Migration}.", migration.Name);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<IReadOnlyDictionary<string, string>> ReadAppliedAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(
            """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                name       TEXT NOT NULL PRIMARY KEY,
                checksum   TEXT NOT NULL,
                applied_at INTEGER NOT NULL
            ) STRICT;
            """,
            static _ => { },
            cancellationToken);

        Dictionary<string, string> applied = new(StringComparer.Ordinal);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT name, checksum FROM schema_migrations";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            applied.Add(reader.GetString(0), reader.GetString(1));
        }

        return applied;
    }

    private static void RejectUnknown(
        IReadOnlyList<DatabaseMigration> migrations,
        IReadOnlyDictionary<string, string> applied)
    {
        string? unknown = applied.Keys
            .Except(migrations.Select(migration => migration.Name), StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();
        if (unknown is not null)
        {
            throw new InvalidOperationException(
                $"The database was changed by a newer version of this application (migration '{unknown}'). "
                + "Start that version, or a later one.");
        }
    }

    private static void RejectChanged(DatabaseMigration migration, string appliedChecksum)
    {
        if (!string.Equals(migration.Checksum, appliedChecksum, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The database was created with a different version of migration '{migration.Name}'. "
                + "Start the application version that created it.");
        }
    }

    private static async Task RunAsync(
        SqliteConnection connection,
        DatabaseMigration migration,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(migration.Script, static _ => { }, cancellationToken);
        await connection.ExecuteAsync(
            "INSERT INTO schema_migrations (name, checksum, applied_at) VALUES ($name, $checksum, $now)",
            command => command
                .With("$name", migration.Name)
                .With("$checksum", migration.Checksum)
                .With("$now", now),
            cancellationToken);
    }
}

using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

/// <summary>
/// Access to the single SQLite file. Connections use WAL, foreign keys, <c>synchronous=FULL</c> and a busy timeout, so
/// local commands can read while the service runs.
/// </summary>
public interface IDatabase
{
    /// <summary>Creates the file with access only for the current account and applies pending migrations in order.</summary>
    Task InitializeAsync(CancellationToken cancellationToken);

    /// <summary>Opens a configured connection. The caller disposes it.</summary>
    Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken);

    /// <summary>Runs work in one immediate write transaction. It commits when the work returns and rolls back when it throws.</summary>
    Task<T> WriteAsync<T>(
        Func<SqliteConnection, SqliteTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken);
}

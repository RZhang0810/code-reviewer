using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

/// <summary>
/// The application's SQLite file. The first use prepares it, so a command that opens the database without calling
/// <see cref="InitializeAsync"/> still finds a protected file with the current schema.
/// </summary>
internal sealed class SqliteDatabase(AppPaths paths, TimeProvider time, ILogger<SqliteDatabase> logger)
    : IDatabase, IDisposable
{
    /// <summary>SQLite's own wait for a lock. It retries faster than the provider's loop, which covers the rest.</summary>
    private const int BusyTimeoutMilliseconds = 5_000;

    /// <summary>Longest wait for another process that holds the write lock.</summary>
    private const int CommandTimeoutSeconds = 15;

    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = paths.DatabaseFile,
        // Never creates a file here: only InitializeAsync creates it, with a restricted access list.
        Mode = SqliteOpenMode.ReadWrite,
        ForeignKeys = true,
        DefaultTimeout = CommandTimeoutSeconds
    }.ToString();

    private readonly SemaphoreSlim _initializeGate = new(1, 1);

    // SQLite allows one writer. Queueing here is fair and does not block a thread, unlike waiting for the file lock.
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    // Stays open so that SQLite does not delete the protected log files and create them again with inherited access.
    private volatile SqliteConnection? _keepAlive;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await _initializeGate.WaitAsync(cancellationToken);
        try
        {
            _keepAlive ??= await PrepareAsync(cancellationToken);
        }
        finally
        {
            _initializeGate.Release();
        }
    }

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        if (_keepAlive is null)
        {
            await InitializeAsync(cancellationToken);
        }

        return await ConnectAsync(cancellationToken);
    }

    /// <summary>
    /// Runs work in one immediate write transaction. Do not call it again from inside <paramref name="work"/>, because
    /// the nested call would wait for its own caller.
    /// </summary>
    public async Task<T> WriteAsync<T>(
        Func<SqliteConnection, SqliteTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            await using SqliteConnection connection = await OpenAsync(cancellationToken);
            await using SqliteTransaction transaction = connection.BeginTransaction(deferred: false);
            T result = await work(connection, transaction, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public void Dispose()
    {
        if (_keepAlive is SqliteConnection connection)
        {
            SqliteConnection.ClearPool(connection);
            connection.Dispose();
        }
    }

    private async Task<SqliteConnection> PrepareAsync(CancellationToken cancellationToken)
    {
        DatabaseFileProtection.Create(paths.DatabaseFile);
        SqliteConnection connection = await ConnectAsync(cancellationToken);
        try
        {
            await EnableWriteAheadLogAsync(connection, cancellationToken);
            await DatabaseMigrator.ApplyAsync(connection, time, logger, cancellationToken);
            DatabaseFileProtection.RestrictLogFiles(paths.DatabaseFile);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private async Task<SqliteConnection> ConnectAsync(CancellationToken cancellationToken)
    {
        SqliteConnection connection = new(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = $"PRAGMA synchronous = FULL; PRAGMA busy_timeout = {BusyTimeoutMilliseconds};";
            await command.ExecuteNonQueryAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task EnableWriteAheadLogAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode = WAL;";
        object? mode = await command.ExecuteScalarAsync(cancellationToken);
        if (!string.Equals(mode as string, "wal", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "SQLite could not enable write-ahead logging. Keep the data directory on a local disk.");
        }
    }
}

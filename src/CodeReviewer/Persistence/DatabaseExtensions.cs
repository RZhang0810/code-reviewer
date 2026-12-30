using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

/// <summary>Shortcuts for work that needs only one statement.</summary>
internal static class DatabaseExtensions
{
    /// <summary>Runs one statement in its own write transaction and returns the number of changed rows.</summary>
    public static Task<int> ExecuteAsync(
        this IDatabase database,
        string sql,
        Action<SqliteCommand> bind,
        CancellationToken cancellationToken) =>
        database.WriteAsync(
            (connection, _, token) => connection.ExecuteAsync(sql, bind, token),
            cancellationToken);

    /// <summary>Runs one changing statement with a RETURNING clause in its own write transaction.</summary>
    public static Task<T?> ExecuteReturningAsync<T>(
        this IDatabase database,
        string sql,
        Action<SqliteCommand> bind,
        RowMapper<T> mapper,
        CancellationToken cancellationToken)
        where T : class =>
        database.WriteAsync(
            (connection, _, token) => connection.FindAsync(sql, bind, mapper, token),
            cancellationToken);

    public static async Task<T?> FindAsync<T>(
        this IDatabase database,
        string sql,
        Action<SqliteCommand> bind,
        RowMapper<T> mapper,
        CancellationToken cancellationToken)
        where T : class
    {
        await using SqliteConnection connection = await database.OpenAsync(cancellationToken);
        return await connection.FindAsync(sql, bind, mapper, cancellationToken);
    }

    public static async Task<IReadOnlyList<T>> ListAsync<T>(
        this IDatabase database,
        string sql,
        Action<SqliteCommand> bind,
        RowMapper<T> mapper,
        CancellationToken cancellationToken)
        where T : class
    {
        await using SqliteConnection connection = await database.OpenAsync(cancellationToken);
        return await connection.ListAsync(sql, bind, mapper, cancellationToken);
    }

    public static async Task<long?> FindNumberAsync(
        this IDatabase database,
        string sql,
        Action<SqliteCommand> bind,
        CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await database.OpenAsync(cancellationToken);
        return await connection.FindNumberAsync(sql, bind, cancellationToken);
    }
}

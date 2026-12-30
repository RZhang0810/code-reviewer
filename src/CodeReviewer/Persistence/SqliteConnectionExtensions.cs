using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

/// <summary>Runs single statements. Commands join the connection's current transaction, if it has one.</summary>
internal static class SqliteConnectionExtensions
{
    /// <summary>Returns the number of rows the statement changed.</summary>
    public static async Task<int> ExecuteAsync(
        this SqliteConnection connection,
        string sql,
        Action<SqliteCommand> bind,
        CancellationToken cancellationToken)
    {
        await using SqliteCommand command = Create(connection, sql, bind);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Returns the first row, or null when there is none.</summary>
    public static async Task<T?> FindAsync<T>(
        this SqliteConnection connection,
        string sql,
        Action<SqliteCommand> bind,
        RowMapper<T> mapper,
        CancellationToken cancellationToken)
        where T : class
    {
        await using SqliteCommand command = Create(connection, sql, bind);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? mapper.Read(reader) : null;
    }

    public static async Task<IReadOnlyList<T>> ListAsync<T>(
        this SqliteConnection connection,
        string sql,
        Action<SqliteCommand> bind,
        RowMapper<T> mapper,
        CancellationToken cancellationToken)
        where T : class
    {
        await using SqliteCommand command = Create(connection, sql, bind);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        List<T> rows = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(mapper.Read(reader));
        }

        return rows;
    }

    /// <summary>Returns the integer in the first column of the first row, or null when there is none.</summary>
    public static async Task<long?> FindNumberAsync(
        this SqliteConnection connection,
        string sql,
        Action<SqliteCommand> bind,
        CancellationToken cancellationToken)
    {
        await using SqliteCommand command = Create(connection, sql, bind);
        object? value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull ? null : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static SqliteCommand Create(SqliteConnection connection, string sql, Action<SqliteCommand> bind)
    {
        SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        bind(command);
        return command;
    }
}

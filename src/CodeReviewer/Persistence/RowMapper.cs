using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

/// <summary>
/// Turns rows of one table into records. A row that cannot be read is reported by table and key only, because stored
/// text can come from a merge request.
/// </summary>
internal sealed class RowMapper<T>(string table, IReadOnlyList<string> keyColumns, Func<SqliteDataReader, T> map)
{
    public T Read(SqliteDataReader reader)
    {
        try
        {
            return map(reader);
        }
        catch (Exception exception) when (IsUnreadable(exception))
        {
            // The original exception is left out on purpose: its message can quote the stored value.
            throw new InvalidDataException(
                $"The row '{DescribeKey(reader)}' in table '{table}' cannot be read ({exception.GetType().Name}).");
        }
    }

    private static bool IsUnreadable(Exception exception) => exception
        is JsonException
        or NotSupportedException
        or FormatException
        or OverflowException
        or ArgumentException
        or InvalidCastException
        or InvalidOperationException
        or InvalidDataException;

    private string DescribeKey(SqliteDataReader reader) =>
        string.Join('/', keyColumns.Select(column => reader.GetValue(reader.GetOrdinal(column))));
}

using System.Data;
using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

/// <summary>Reads columns by name in the storage format used by every table.</summary>
internal static class SqliteDataReaderExtensions
{
    public static string Text(this SqliteDataReader reader, string column) => reader.GetString(column);

    public static string? OptionalText(this SqliteDataReader reader, string column) =>
        reader.IsDBNull(column) ? null : reader.GetString(column);

    public static long Number(this SqliteDataReader reader, string column) => reader.GetInt64(column);

    public static long? OptionalNumber(this SqliteDataReader reader, string column) =>
        reader.IsDBNull(column) ? null : reader.GetInt64(column);

    public static bool Flag(this SqliteDataReader reader, string column) => reader.GetInt64(column) != 0;

    public static Guid Id(this SqliteDataReader reader, string column) => Guid.ParseExact(reader.GetString(column), "N");

    public static Guid? OptionalId(this SqliteDataReader reader, string column) =>
        reader.IsDBNull(column) ? null : reader.Id(column);

    public static DateTimeOffset Instant(this SqliteDataReader reader, string column) =>
        DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(column));

    public static DateTimeOffset? OptionalInstant(this SqliteDataReader reader, string column) =>
        reader.IsDBNull(column) ? null : reader.Instant(column);

    public static TEnum Name<TEnum>(this SqliteDataReader reader, string column)
        where TEnum : struct, Enum => Enum.Parse<TEnum>(reader.GetString(column));

    public static TEnum? OptionalName<TEnum>(this SqliteDataReader reader, string column)
        where TEnum : struct, Enum => reader.IsDBNull(column) ? null : reader.Name<TEnum>(column);

    public static T Json<T>(this SqliteDataReader reader, string column)
        where T : class => StoredJson.Read<T>(reader.GetString(column));

    public static T? OptionalJson<T>(this SqliteDataReader reader, string column)
        where T : class => reader.IsDBNull(column) ? null : reader.Json<T>(column);

    public static ProjectKey Project(this SqliteDataReader reader) =>
        new(reader.Text("instance_key"), reader.Number("project_id"));

    public static MergeRequestKey MergeRequest(this SqliteDataReader reader) =>
        new(reader.Text("instance_key"), reader.Number("project_id"), reader.Number("merge_request_iid"));
}

using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

/// <summary>Binds parameters in the storage format used by every table.</summary>
internal static class SqliteCommandExtensions
{
    public static SqliteCommand With(this SqliteCommand command, string name, object? value)
    {
        command.Parameters.AddWithValue(name, ToStoredValue(value));
        return command;
    }

    /// <summary>Binds <c>$instance</c> and <c>$project</c>.</summary>
    public static SqliteCommand With(this SqliteCommand command, ProjectKey project) => command
        .With("$instance", project.InstanceKey)
        .With("$project", project.ProjectId);

    /// <summary>Binds <c>$instance</c>, <c>$project</c> and <c>$iid</c>.</summary>
    public static SqliteCommand With(this SqliteCommand command, MergeRequestKey mergeRequest) => command
        .With(mergeRequest.Project)
        .With("$iid", mergeRequest.Iid);

    private static object ToStoredValue(object? value) => value switch
    {
        null => DBNull.Value,
        string or long or int => value,
        bool flag => flag ? 1L : 0L,
        Guid id => id.ToString("N"),
        DateTimeOffset instant => instant.ToUnixTimeMilliseconds(),
        TimeSpan duration => (long)duration.TotalMilliseconds,
        Enum name => name.ToString(),
        _ => throw new ArgumentException($"Values of type {value.GetType().Name} have no storage format.", nameof(value))
    };
}

namespace CodeReviewer.Recovery;

/// <summary>Deletes leftovers in directories that only this application writes to. Links are never followed.</summary>
internal static class OwnedFiles
{
    /// <summary>Lists direct children without failing on entries that disappear or cannot be read.</summary>
    public static EnumerationOptions DirectChildren { get; } = new()
    {
        AttributesToSkip = FileAttributes.None,
        IgnoreInaccessible = true
    };

    private static readonly EnumerationOptions WholeTree = new()
    {
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = true,
        RecurseSubdirectories = true
    };

    public static bool IsLink(FileSystemInfo entry) => entry.Attributes.HasFlag(FileAttributes.ReparsePoint);

    /// <summary>True when the entry was neither created nor changed since <paramref name="time"/>.</summary>
    public static bool IsOlderThan(FileSystemInfo entry, DateTimeOffset time) =>
        entry.CreationTimeUtc < time.UtcDateTime && entry.LastWriteTimeUtc < time.UtcDateTime;

    public static void Delete(FileSystemInfo entry)
    {
        if (entry is not DirectoryInfo directory)
        {
            entry.Attributes = FileAttributes.Normal;
            entry.Delete();
            return;
        }

        if (IsLink(directory))
        {
            directory.Delete(recursive: false);
            return;
        }

        foreach (FileSystemInfo child in directory.EnumerateFileSystemInfos("*", WholeTree))
        {
            if (child.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                child.Attributes &= ~FileAttributes.ReadOnly;
            }
        }

        directory.Delete(recursive: true);
    }
}

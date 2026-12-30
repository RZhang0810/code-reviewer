namespace CodeReviewer.Checkout;

/// <summary>File system operations that never follow a symbolic link or junction.</summary>
internal static class SafeDirectory
{
    private const string RetiredPrefix = "source.deleted-";

    // The default options skip hidden and system entries, which must be seen here.
    private static readonly EnumerationOptions AllEntries = new()
    {
        AttributesToSkip = FileAttributes.None,
        IgnoreInaccessible = false
    };

    /// <summary>
    /// Joins folder names below a root. Rejects a name that Windows would read as another path, such as one with a
    /// separator, two dots or a trailing dot.
    /// </summary>
    public static string Combine(string root, params ReadOnlySpan<string> names)
    {
        string path = Path.TrimEndingDirectorySeparator(root);
        foreach (string name in names)
        {
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                throw new ArgumentException("A workspace folder name is not valid.", nameof(names));
            }

            string combined = Path.Combine(path, name);
            if (!string.Equals(Path.GetFullPath(combined), combined, StringComparison.Ordinal))
            {
                throw new ArgumentException("A workspace folder name is not valid.", nameof(names));
            }

            path = combined;
        }

        return path;
    }

    /// <summary>True when an existing folder between the root and the path, or the path itself, is a link.</summary>
    public static bool ContainsLink(string root, string path)
    {
        string end = Path.TrimEndingDirectorySeparator(root);
        string? current = path;
        while (current is not null && current.Length > end.Length)
        {
            if (Directory.Exists(current) && IsLink(File.GetAttributes(current)))
            {
                return true;
            }

            current = Path.GetDirectoryName(current);
        }

        return false;
    }

    public static bool IsLink(FileAttributes attributes) => attributes.HasFlag(FileAttributes.ReparsePoint);

    public static IEnumerable<FileSystemInfo> Enumerate(string directory) =>
        new DirectoryInfo(directory).EnumerateFileSystemInfos("*", AllEntries);

    /// <summary>
    /// Moves the source folder aside and then deletes it. The move is one step, so a folder that another program holds
    /// open stays complete. Folders left by an earlier failed deletion are deleted as well.
    /// </summary>
    public static void Retire(CheckoutLayout layout)
    {
        if (Directory.Exists(layout.SourceDirectory))
        {
            string retired = Path.Combine(layout.LaunchDirectory, $"{RetiredPrefix}{Guid.NewGuid():N}");
            Directory.Move(layout.SourceDirectory, retired);
        }

        foreach (string leftover in Directory.GetDirectories(layout.LaunchDirectory, $"{RetiredPrefix}*"))
        {
            Delete(new DirectoryInfo(leftover));
        }
    }

    /// <summary>Deletes a file or a folder with its content. A link is removed and its target is left alone.</summary>
    public static void Delete(FileSystemInfo entry)
    {
        if (entry is DirectoryInfo directory && !IsLink(entry.Attributes))
        {
            foreach (FileSystemInfo child in Enumerate(directory.FullName))
            {
                Delete(child);
            }
        }

        // Git marks its object files read-only, and Windows refuses to delete those.
        if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
        {
            entry.Attributes &= ~FileAttributes.ReadOnly;
        }

        entry.Delete();
    }
}

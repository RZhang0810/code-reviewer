using System.Security.AccessControl;
using System.Security.Principal;

namespace CodeReviewer.Persistence;

/// <summary>
/// Limits the database and its log files to the current Windows account, whatever the data directory would let them
/// inherit.
/// </summary>
internal static class DatabaseFileProtection
{
    private static readonly string[] LogFileSuffixes = ["-wal", "-shm"];

    /// <summary>Creates the file when it is missing. A new file is restricted from the moment it exists.</summary>
    public static void Create(string databaseFile)
    {
        FileInfo file = new(databaseFile);
        if (file.DirectoryName is { } directory)
        {
            PrivateStorage.CreateDirectory(directory);
        }

        using (file.Create(
            FileMode.OpenOrCreate,
            FileSystemRights.Read | FileSystemRights.Write,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 4096,
            FileOptions.None,
            CreateSecurity()))
        {
        }

        Restrict(databaseFile);
    }

    /// <summary>Covers the files that SQLite itself creates next to the database.</summary>
    public static void RestrictLogFiles(string databaseFile)
    {
        foreach (string suffix in LogFileSuffixes)
        {
            string logFile = databaseFile + suffix;
            if (File.Exists(logFile))
            {
                Restrict(logFile);
            }
        }
    }

    private static void Restrict(string path) => new FileInfo(path).SetAccessControl(CreateSecurity());

    private static FileSecurity CreateSecurity()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier account = identity.User
            ?? throw new InvalidOperationException("The current Windows account has no security identifier.");
        FileSecurity security = new();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(
            account,
            FileSystemRights.FullControl,
            AccessControlType.Allow));
        return security;
    }
}

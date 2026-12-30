using System.Security.AccessControl;
using System.Security.Principal;

namespace CodeReviewer.Common;

/// <summary>
/// Creates directories and files that only the current user, SYSTEM and Administrators can open. The rules are
/// explicit and not inherited, so a permissive parent folder does not weaken them.
/// </summary>
internal static class PrivateStorage
{
    /// <summary>Creates missing directories with private access. Existing directories keep their permissions.</summary>
    public static void CreateDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            return;
        }

        string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path));
        if (parent is not null)
        {
            CreateDirectory(parent);
        }

        new DirectoryInfo(path).Create(CreateDirectorySecurity());
    }

    /// <summary>Checks existing roots without changing their permissions or creating missing folders.</summary>
    public static IEnumerable<string> GetAccessWarnings(AppPaths paths) =>
        new[] { paths.DataDirectory, paths.WorkspaceRoot }
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(Directory.Exists)
            .Select(GetAccessWarning)
            .OfType<string>();

    private static string? GetAccessWarning(string path)
    {
        DirectorySecurity security;
        try
        {
            security = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"Could not check permissions on '{path}'. Make sure the directory is private.";
        }

        SecurityIdentifier[] trusted = GetTrustedIdentities();
        AuthorizationRuleCollection rules = security.GetAccessRules(
            includeExplicit: true,
            includeInherited: true,
            typeof(SecurityIdentifier));
        foreach (FileSystemAccessRule rule in rules)
        {
            // Windows can grant traverse-only access under LocalAppData. It does not expose directory contents.
            if (rule.AccessControlType == AccessControlType.Allow
                && !rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)
                && (rule.FileSystemRights & ~(FileSystemRights.Traverse | FileSystemRights.Synchronize)) != 0
                && rule.IdentityReference is SecurityIdentifier identity
                && !identity.IsWellKnown(WellKnownSidType.CreatorOwnerSid)
                && !trusted.Contains(identity))
            {
                return $"Other accounts have access to '{path}'. Use a private directory.";
            }
        }

        return null;
    }

    /// <summary>Writes a private temporary file next to the target, flushes it to disk and then replaces the target.</summary>
    public static void WriteAtomically(string path, ReadOnlySpan<byte> content)
    {
        string directory = Path.GetDirectoryName(path)
            ?? throw new ArgumentException("The path must include a directory.", nameof(path));
        string temporaryPath = Path.Combine(directory, $"{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (FileStream stream = CreateFile(temporaryPath))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    /// <summary>Reads a whole file without blocking a writer that replaces it at the same time.</summary>
    public static byte[] ReadAllBytes(string path, int maxBytes)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > maxBytes)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} is larger than {maxBytes} bytes.");
        }

        byte[] content = new byte[stream.Length];
        stream.ReadExactly(content);
        return content;
    }

    private static FileStream CreateFile(string path) =>
        new FileInfo(path).Create(
            FileMode.CreateNew,
            FileSystemRights.Write | FileSystemRights.Synchronize,
            FileShare.None,
            bufferSize: 4096,
            FileOptions.None,
            CreateFileSecurity());

    private static DirectorySecurity CreateDirectorySecurity()
    {
        DirectorySecurity security = new();
        AddPrivateRules(security, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
        return security;
    }

    private static FileSecurity CreateFileSecurity()
    {
        FileSecurity security = new();
        AddPrivateRules(security, InheritanceFlags.None);
        return security;
    }

    private static void AddPrivateRules(FileSystemSecurity security, InheritanceFlags inheritance)
    {
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (SecurityIdentifier identity in GetTrustedIdentities())
        {
            security.AddAccessRule(new FileSystemAccessRule(
                identity,
                FileSystemRights.FullControl,
                inheritance,
                PropagationFlags.None,
                AccessControlType.Allow));
        }
    }

    private static SecurityIdentifier[] GetTrustedIdentities()
    {
        using WindowsIdentity current = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = current.User
            ?? throw new InvalidOperationException("The current Windows account has no security identifier.");
        return
        [
            user,
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)
        ];
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The original failure matters more than a leftover temporary file.
        }
    }
}

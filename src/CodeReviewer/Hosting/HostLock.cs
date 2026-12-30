namespace CodeReviewer.Hosting;

/// <summary>An open file that marks this process as the only host of a data directory. Windows releases it on any exit.</summary>
internal sealed class HostLock : IDisposable
{
    private const int SharingViolation = unchecked((int)0x80070020);

    private readonly FileStream _file;

    private HostLock(FileStream file)
    {
        _file = file;
    }

    /// <summary>Creates the data directory if needed. Returns null when another process holds the lock.</summary>
    public static HostLock? TryAcquire(AppPaths paths)
    {
        PrivateStorage.CreateDirectory(paths.DataDirectory);
        try
        {
            return new HostLock(new FileStream(
                paths.HostLockFile,
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None));
        }
        catch (IOException exception) when (exception.HResult == SharingViolation)
        {
            return null;
        }
    }

    public static bool IsHeld(AppPaths paths)
    {
        try
        {
            using FileStream probe = new(
                paths.HostLockFile,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (IOException exception) when (exception.HResult == SharingViolation)
        {
            return true;
        }
    }

    public void Dispose() => _file.Dispose();
}

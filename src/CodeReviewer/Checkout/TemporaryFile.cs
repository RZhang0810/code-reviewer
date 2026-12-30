namespace CodeReviewer.Checkout;

/// <summary>A unique path in the temporary directory. The file is created by its user and deleted on disposal.</summary>
internal sealed class TemporaryFile : IDisposable
{
    public TemporaryFile(AppPaths paths, string extension)
    {
        Directory.CreateDirectory(paths.TemporaryDirectory);
        FullPath = Path.Combine(paths.TemporaryDirectory, $"git-{Guid.NewGuid():N}.{extension}");
    }

    public string FullPath { get; }

    public void Dispose()
    {
        try
        {
            File.Delete(FullPath);

            // Git leaves this beside an index file when it is ended early.
            File.Delete($"{FullPath}.lock");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The startup cleanup of the temporary directory removes what is still in use now.
        }
    }
}

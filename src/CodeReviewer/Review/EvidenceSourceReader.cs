using System.Text;

namespace CodeReviewer.Review;

/// <summary>Reads tracked text files from the pinned checkout. This is much faster than one Git process per file.</summary>
internal static class EvidenceSourceReader
{
    private const int BinaryProbeBytes = 8000;

    /// <summary>
    /// Returns null for a missing, large, binary or linked file. A link in the repository could point to any file of
    /// this account, so links are never followed.
    /// </summary>
    public static async Task<string?> ReadAsync(
        string sourceDirectory,
        string path,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceDirectory)) + Path.DirectorySeparatorChar;
        try
        {
            FileInfo file = new(Path.GetFullPath(Path.Combine(root, path)));
            if (!file.FullName.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                || !file.Exists
                || file.Length > maxBytes
                || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return null;
            }

            byte[] content = await File.ReadAllBytesAsync(file.FullName, cancellationToken);
            return content.AsSpan(0, Math.Min(content.Length, BinaryProbeBytes)).Contains((byte)0)
                ? null
                : Encoding.UTF8.GetString(content).TrimStart('\uFEFF');
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}

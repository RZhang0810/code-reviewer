using System.Globalization;

namespace CodeReviewer.Checkout;

/// <summary>One entry of <c>git ls-tree -z</c>.</summary>
/// <param name="Size">File size in bytes when the listing was asked for sizes.</param>
internal sealed record TreeEntry(string Mode, string ObjectId, long? Size, string Path)
{
    public const string SymbolicLinkMode = "120000";
    public const string SubmoduleMode = "160000";

    public bool IsSubmodule => Mode == SubmoduleMode;

    /// <summary>True for normal and executable files, false for links, submodules and folders.</summary>
    public bool IsRegularFile => Mode.StartsWith("100", StringComparison.Ordinal);

    public static IEnumerable<TreeEntry> Parse(string output)
    {
        foreach (string record in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            // mode SP type SP object [SP+ size] TAB path
            int tab = record.IndexOf('\t', StringComparison.Ordinal);
            if (tab < 0)
            {
                continue;
            }

            string[] fields = record[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 3)
            {
                continue;
            }

            bool hasSize = long.TryParse(
                fields.ElementAtOrDefault(3),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out long size);
            yield return new TreeEntry(fields[0], fields[2], hasSize ? size : null, record[(tab + 1)..]);
        }
    }
}

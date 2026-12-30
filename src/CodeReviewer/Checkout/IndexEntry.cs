namespace CodeReviewer.Checkout;

/// <summary>One entry of <c>git ls-files -s -v -z</c>.</summary>
/// <param name="Hidden">True when a flag on the entry makes <c>git status</c> skip it.</param>
internal sealed record IndexEntry(bool Hidden, string Mode, string ObjectId, string Path)
{
    private const char SkipWorkTree = 'S';

    public bool IsSubmodule => Mode == TreeEntry.SubmoduleMode;

    public static IEnumerable<IndexEntry> Parse(string output)
    {
        foreach (string record in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            // tag SP mode SP object SP stage TAB path
            int tab = record.IndexOf('\t', StringComparison.Ordinal);
            string[] fields = tab < 0 ? [] : record[..tab].Split(' ');
            if (fields.Length != 4)
            {
                continue;
            }

            char tag = fields[0][0];

            // Git prints a lowercase tag for an entry that is assumed to be unchanged.
            bool hidden = char.IsAsciiLetterLower(tag) || tag == SkipWorkTree;
            yield return new IndexEntry(hidden, fields[1], fields[2], record[(tab + 1)..]);
        }
    }
}

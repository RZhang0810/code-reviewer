using System.Text.RegularExpressions;
using CodeReviewer.Checkout;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Publication;

/// <summary>
/// Turns a finding's location into a GitLab diff position. GitLab wants only the new line for an added line, only the
/// old line for a removed line and both for an unchanged line, so the diff itself has to be read.
/// </summary>
internal static partial class DiffPositionResolver
{
    /// <summary>Returns null when the location is not inside the diff that GitLab shows.</summary>
    public static NewDiffPosition? Resolve(
        IReadOnlyList<GitLabDiffFile> files,
        CodeLocation location,
        RevisionIdentity revision)
    {
        if (location.StartLine is not int start)
        {
            return null;
        }

        GitLabDiffFile? file = FindFile(files, location);
        if (file is null || file.Collapsed || file.TooLarge || string.IsNullOrEmpty(file.Diff))
        {
            return null;
        }

        int end = Math.Max(start, location.EndLine ?? start);
        DiffLine? line = ChooseLine(ParseLines(file.Diff), location.Side, start, end);
        return line is null
            ? null
            : new NewDiffPosition(
                revision.BaseSha,
                revision.StartSha,
                revision.HeadSha,
                file.OldPath,
                file.NewPath,
                line.OldLine,
                line.NewLine);
    }

    private static GitLabDiffFile? FindFile(IReadOnlyList<GitLabDiffFile> files, CodeLocation location) =>
        files.FirstOrDefault(file => file.NewPath == location.NewPath && file.OldPath == location.OldPath)
        ?? files.FirstOrDefault(file =>
            (location.Side == DiffSide.New ? file.NewPath : file.OldPath) == location.Path);

    /// <summary>Prefers the last changed line of the range, then the last unchanged line that the diff shows.</summary>
    private static DiffLine? ChooseLine(IEnumerable<DiffLine> lines, DiffSide side, int start, int end)
    {
        DiffLine[] inRange =
        [
            .. lines.Where(line => (side == DiffSide.New ? line.NewLine : line.OldLine) is int number
                && number >= start
                && number <= end)
        ];
        return inRange.LastOrDefault(line => line.OldLine is null || line.NewLine is null) ?? inRange.LastOrDefault();
    }

    private static IEnumerable<DiffLine> ParseLines(string diff)
    {
        int oldLine = 0;
        int newLine = 0;
        int oldRemaining = 0;
        int newRemaining = 0;
        foreach (string text in diff.Split('\n'))
        {
            // The header's line counts decide where a hunk ends, so content that looks like a header is not misread.
            if (oldRemaining <= 0 && newRemaining <= 0)
            {
                Match header = HunkHeader().Match(text);
                if (header.Success)
                {
                    oldLine = ReadNumber(header.Groups[1], 0);
                    oldRemaining = ReadNumber(header.Groups[2], 1);
                    newLine = ReadNumber(header.Groups[3], 0);
                    newRemaining = ReadNumber(header.Groups[4], 1);
                }

                continue;
            }

            switch (text.Length > 0 ? text[0] : ' ')
            {
                case '+':
                    yield return new DiffLine(null, newLine++);
                    newRemaining--;
                    break;
                case '-':
                    yield return new DiffLine(oldLine++, null);
                    oldRemaining--;
                    break;
                case '\\':
                    // "\ No newline at end of file" is not a line.
                    break;
                default:
                    yield return new DiffLine(oldLine++, newLine++);
                    oldRemaining--;
                    newRemaining--;
                    break;
            }
        }
    }

    private static int ReadNumber(Group group, int fallback) =>
        group.Success && int.TryParse(group.ValueSpan, out int number) ? number : fallback;

    [GeneratedRegex(@"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@", RegexOptions.CultureInvariant)]
    private static partial Regex HunkHeader();
}

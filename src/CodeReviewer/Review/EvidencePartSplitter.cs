using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeReviewer.Review;

/// <summary>
/// Cuts text into parts that an agent can read at once. It prefers to cut before a file or section, then before a hunk
/// or paragraph. A part that starts anywhere else says what it continues, including the diff line numbers.
/// </summary>
/// <param name="patch">True for a unified patch, false for <see cref="EvidenceText"/>.</param>
internal sealed partial class EvidencePartSplitter(bool patch)
{
    /// <summary>Leaves room for the heading of a part within 1500 lines and 200 KB.</summary>
    public const int MaxLines = 1490;
    public const int MaxBytes = 195_000;

    private const int MaxLineLength = 20_000;

    private readonly List<EvidencePart> _parts = [];
    private List<string> _lines = [];
    private int _bytes;
    private string? _section;
    private string? _hunk;
    private int _oldLine;
    private int _newLine;

    /// <summary>How many extremely long lines were shortened.</summary>
    public int ShortenedLines { get; private set; }

    /// <summary>Adds text that uses LF. A carriage return before it belongs to the content and is kept.</summary>
    public void AddText(string text)
    {
        ReadOnlySpan<char> rest = text;
        while (rest.Length > 0)
        {
            int end = rest.IndexOf('\n');
            Add((end < 0 ? rest : rest[..end]).ToString());
            rest = end < 0 ? [] : rest[(end + 1)..];
        }
    }

    public void Add(string line)
    {
        string bounded = Bound(line);
        int size = Measure(bounded);
        while (_lines.Count > 0 && (_lines.Count >= MaxLines || _bytes + size > MaxBytes))
        {
            Cut();
        }

        _lines.Add(bounded);
        _bytes += size;
    }

    public IReadOnlyList<EvidencePart> Finish()
    {
        if (_lines.Count > 0)
        {
            Commit(_lines.Count);
        }

        return _parts;
    }

    private void Cut()
    {
        int section = _lines.FindLastIndex(IsSection);
        int minor = _lines.FindLastIndex(IsMinorBoundary);
        Commit(section > 0 ? section : minor > 0 ? minor : _lines.Count);
    }

    private void Commit(int count)
    {
        List<string> committed = _lines[..count];
        _parts.Add(new EvidencePart(committed, DescribeStart(committed[0])));
        foreach (string line in committed)
        {
            Track(line);
        }

        _lines = _lines[count..];
        _bytes = _lines.Sum(Measure);
    }

    /// <summary>The tracked position is the end of the previous part, which is where this part starts.</summary>
    private string? DescribeStart(string firstLine)
    {
        if (_section is null || IsSection(firstLine))
        {
            return null;
        }

        return _hunk is null || IsMinorBoundary(firstLine)
            ? _section
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{_section}, inside hunk \"{_hunk}\" at old line {_oldLine}, new line {_newLine}");
    }

    private void Track(string line)
    {
        if (IsSection(line))
        {
            _section = line;
            _hunk = null;
        }
        else if (patch && HunkPattern().Match(line) is { Success: true } hunk)
        {
            _hunk = hunk.Value;
            _oldLine = int.Parse(hunk.Groups["old"].ValueSpan, CultureInfo.InvariantCulture);
            _newLine = int.Parse(hunk.Groups["new"].ValueSpan, CultureInfo.InvariantCulture);
        }
        else if (_hunk is not null && line.Length > 0)
        {
            _oldLine += line[0] is ' ' or '-' ? 1 : 0;
            _newLine += line[0] is ' ' or '+' ? 1 : 0;
        }
    }

    private bool IsSection(string line) =>
        line.StartsWith(patch ? "diff --git " : EvidenceText.SectionPrefix, StringComparison.Ordinal);

    private bool IsMinorBoundary(string line) =>
        patch ? line.StartsWith("@@ ", StringComparison.Ordinal) : line.Length == 0;

    private string Bound(string line)
    {
        if (line.Length <= MaxLineLength)
        {
            return line;
        }

        ShortenedLines++;
        int length = char.IsHighSurrogate(line[MaxLineLength - 1]) ? MaxLineLength - 1 : MaxLineLength;
        return $"{line[..length]} (shortened: {length} of {line.Length} characters)";
    }

    private static int Measure(string line) => Encoding.UTF8.GetByteCount(line) + 1;

    [GeneratedRegex(@"^@@ -(?<old>\d{1,9})(?:,\d+)? \+(?<new>\d{1,9})(?:,\d+)? @@", RegexOptions.CultureInvariant)]
    private static partial Regex HunkPattern();
}

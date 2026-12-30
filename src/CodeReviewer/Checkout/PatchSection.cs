using System.Text;
using System.Text.RegularExpressions;

namespace CodeReviewer.Checkout;

/// <summary>The hunks of one file in a patch: its commentable lines, and enough text to recognize an LFS pointer.</summary>
internal sealed partial class PatchSection
{
    // An LFS pointer has exactly three lines. One more is kept, so that a longer file is not taken for a pointer.
    private const int KeptLines = 4;

    private readonly List<DiffLine> _lines = [];
    private readonly List<string> _oldStart = [];
    private readonly List<string> _newStart = [];

    public IReadOnlyList<DiffLine> Lines => _lines;
    public int AddedLines { get; private set; }
    public int RemovedLines { get; private set; }

    public void AddContext(int oldLine, int newLine, ReadOnlySpan<byte> text)
    {
        _lines.Add(new DiffLine(oldLine, newLine));
        KeepStart(_oldStart, oldLine, text);
        KeepStart(_newStart, newLine, text);
    }

    public void AddNew(int newLine, ReadOnlySpan<byte> text)
    {
        _lines.Add(new DiffLine(null, newLine));
        AddedLines++;
        KeepStart(_newStart, newLine, text);
    }

    public void AddOld(int oldLine, ReadOnlySpan<byte> text)
    {
        _lines.Add(new DiffLine(oldLine, null));
        RemovedLines++;
        KeepStart(_oldStart, oldLine, text);
    }

    /// <summary>
    /// True when the file is a complete LFS pointer on the given side. A change to any of a pointer's three lines also
    /// shows the next three lines, so further content of a longer file is always visible here and rules a pointer out.
    /// </summary>
    public bool IsLfsPointer(bool oldSide)
    {
        List<string> lines = oldSide ? _oldStart : _newStart;
        return lines.Count == 3
            && lines[0] == "version https://git-lfs.github.com/spec/v1"
            && ObjectLine().IsMatch(lines[1])
            && SizeLine().IsMatch(lines[2]);
    }

    private static void KeepStart(List<string> start, int line, ReadOnlySpan<byte> text)
    {
        if (start.Count < KeptLines && line == start.Count + 1)
        {
            start.Add(Encoding.UTF8.GetString(text));
        }
    }

    [GeneratedRegex("^oid sha256:[0-9a-f]{64}\\z")]
    private static partial Regex ObjectLine();

    [GeneratedRegex("^size [0-9]+\\z")]
    private static partial Regex SizeLine();
}

using System.Buffers.Text;

namespace CodeReviewer.Checkout;

/// <summary>
/// Reads the line numbers of a unified diff. The hunk header says how many lines follow, so file content that looks
/// like a header is never mistaken for one. File names are not read: Git writes the files in the order of its raw list.
/// </summary>
internal sealed class PatchReader
{
    private readonly List<PatchSection> _sections = [];
    private int _oldLine;
    private int _newLine;
    private int _oldRemaining;
    private int _newRemaining;

    private PatchReader()
    {
    }

    public static async Task<IReadOnlyList<PatchSection>> ReadAsync(string file, CancellationToken cancellationToken)
    {
        await using FileStream stream = new(
            file,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 0,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        LineStartReader lines = new(stream);
        PatchReader reader = new();
        while (await lines.ReadAsync(cancellationToken))
        {
            reader.Accept(lines.Start);
        }

        return reader._sections;
    }

    private void Accept(ReadOnlySpan<byte> line)
    {
        if (_oldRemaining > 0 || _newRemaining > 0)
        {
            AcceptContent(line);
        }
        else if (line.StartsWith("@@ "u8))
        {
            AcceptHunkHeader(line);
        }
        else if (line.StartsWith("diff --git "u8))
        {
            _sections.Add(new PatchSection());
        }
    }

    private void AcceptContent(ReadOnlySpan<byte> line)
    {
        PatchSection section = _sections[^1];
        byte marker = line.IsEmpty ? (byte)' ' : line[0];
        ReadOnlySpan<byte> text = line.IsEmpty ? line : line[1..];
        switch (marker)
        {
            case (byte)'+':
                section.AddNew(_newLine++, text);
                _newRemaining--;
                break;
            case (byte)'-':
                section.AddOld(_oldLine++, text);
                _oldRemaining--;
                break;
            case (byte)'\\':
                // "\ No newline at end of file" is not a line of the file.
                break;
            default:
                section.AddContext(_oldLine++, _newLine++, text);
                _oldRemaining--;
                _newRemaining--;
                break;
        }
    }

    /// <summary><c>@@ -old[,count] +new[,count] @@</c>. A missing count means one line.</summary>
    private void AcceptHunkHeader(ReadOnlySpan<byte> line)
    {
        ReadOnlySpan<byte> rest = line[3..];
        bool valid = _sections.Count > 0
            && TryReadRange(ref rest, (byte)'-', out _oldLine, out _oldRemaining)
            && TryReadRange(ref rest, (byte)'+', out _newLine, out _newRemaining);
        if (!valid)
        {
            throw new InvalidDataException("Git returned an unexpected hunk header.");
        }
    }

    private static bool TryReadRange(ref ReadOnlySpan<byte> text, byte sign, out int start, out int count)
    {
        start = 0;
        count = 1;
        if (text.IsEmpty || text[0] != sign || !Utf8Parser.TryParse(text[1..], out start, out int used))
        {
            return false;
        }

        text = text[(used + 1)..];
        if (!text.IsEmpty && text[0] == (byte)',')
        {
            if (!Utf8Parser.TryParse(text[1..], out count, out used))
            {
                return false;
            }

            text = text[(used + 1)..];
        }

        if (text.IsEmpty || text[0] != (byte)' ')
        {
            return false;
        }

        text = text[1..];
        return true;
    }
}

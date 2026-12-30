using System.Globalization;
using System.Text;

namespace CodeReviewer.Checkout;

/// <summary>
/// Reads the output of <c>git diff --raw --numstat -z</c>. All raw records come first, then one line count record for
/// each of them. Paths are separated by zero bytes, so no quoting is involved.
/// </summary>
internal sealed class RawChangeParser
{
    private const string BinaryCount = "-";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly byte[] _content;
    private int _position;

    private RawChangeParser(byte[] content)
    {
        _content = content;
    }

    public static IReadOnlyList<RawChange> Parse(byte[] content) => new RawChangeParser(content).ParseAll();

    private List<RawChange> ParseAll()
    {
        List<RawChange> changes = [];
        while (_position < _content.Length && _content[_position] == (byte)':')
        {
            changes.Add(ReadRawRecord());
        }

        Dictionary<string, (int? Added, int? Removed)> counts = new(StringComparer.Ordinal);
        while (_position < _content.Length)
        {
            ReadCountRecord(counts);
        }

        return changes.ConvertAll(change => AddCounts(change, counts));
    }

    /// <summary><c>:old-mode new-mode old-id new-id status NUL path NUL [new-path NUL]</c></summary>
    private RawChange ReadRawRecord()
    {
        string[] fields = ReadToken(out _)[1..].Split(' ');
        if (fields.Length != 5 || fields[4].Length == 0)
        {
            throw new InvalidDataException("Git returned an unexpected list of changes.");
        }

        char status = fields[4][0];
        string oldPath = ReadToken(out bool validOld);
        string newPath = oldPath;
        bool validNew = true;
        if (status is 'R' or 'C')
        {
            newPath = ReadToken(out validNew);
        }

        return new RawChange(
            status,
            fields[0],
            fields[1],
            fields[2],
            fields[3],
            oldPath,
            newPath,
            AddedLines: null,
            RemovedLines: null,
            validOld && validNew);
    }

    /// <summary><c>added TAB removed TAB path NUL</c>, or for a rename an empty path followed by both names.</summary>
    private void ReadCountRecord(Dictionary<string, (int? Added, int? Removed)> counts)
    {
        string[] fields = ReadToken(out _).Split('\t', 3);
        if (fields.Length != 3)
        {
            throw new InvalidDataException("Git returned unexpected line counts.");
        }

        string path = fields[2];
        if (path.Length == 0)
        {
            ReadToken(out _);
            path = ReadToken(out _);
        }

        counts[path] = (ParseCount(fields[0]), ParseCount(fields[1]));
    }

    private static RawChange AddCounts(RawChange change, Dictionary<string, (int? Added, int? Removed)> counts)
    {
        // Git leaves a file out when it finds no changed line. The comparison with the patch reports any mismatch.
        (int? Added, int? Removed) count = counts.GetValueOrDefault(change.NewPath, (0, 0));
        return change with { AddedLines = count.Added, RemovedLines = count.Removed };
    }

    private static int? ParseCount(string value) =>
        value == BinaryCount ? null : int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);

    private string ReadToken(out bool valid)
    {
        ReadOnlySpan<byte> rest = _content.AsSpan(_position);
        int end = rest.IndexOf((byte)0);
        if (end < 0)
        {
            throw new InvalidDataException("Git returned an incomplete list of changes.");
        }

        _position += end + 1;
        ReadOnlySpan<byte> token = rest[..end];
        try
        {
            valid = true;
            return StrictUtf8.GetString(token);
        }
        catch (DecoderFallbackException)
        {
            valid = false;
            return Encoding.UTF8.GetString(token);
        }
    }
}

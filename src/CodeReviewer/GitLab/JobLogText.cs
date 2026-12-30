using System.Text;
using System.Text.RegularExpressions;

namespace CodeReviewer.GitLab;

/// <summary>Turns raw job log bytes into plain text.</summary>
internal static partial class JobLogText
{
    /// <summary>One invalid byte becomes one character, so the text never grows past the requested size.</summary>
    private static readonly Encoding Utf8 = Encoding.GetEncoding(
        "utf-8",
        EncoderFallback.ReplacementFallback,
        new DecoderReplacementFallback("?"));

    /// <param name="log">The log, or its last part.</param>
    /// <param name="isTruncated">True when the start was cut off, possibly inside a character or escape sequence.</param>
    public static string Clean(ReadOnlySpan<byte> log, bool isTruncated)
    {
        string text = Utf8.GetString(isTruncated ? SkipBrokenStart(log) : log);
        text = SectionMarkerPattern().Replace(text, string.Empty);
        text = EscapeSequencePattern().Replace(text, string.Empty);
        return ControlCharacterPattern().Replace(text.ReplaceLineEndings("\n"), string.Empty);
    }

    /// <summary>Drops the partial first line. In one very long line, drops only the rest of a split character.</summary>
    private static ReadOnlySpan<byte> SkipBrokenStart(ReadOnlySpan<byte> log)
    {
        int lineEnd = log.IndexOf((byte)'\n');
        if (lineEnd >= 0 && lineEnd < log.Length - 1)
        {
            return log[(lineEnd + 1)..];
        }

        int start = 0;
        while (start < log.Length && (log[start] & 0xC0) == 0x80)
        {
            start++;
        }

        return log[start..];
    }

    /// <summary>For example <c>section_start:1560896352:build[collapsed=true]</c>, with the control codes that hide it.</summary>
    [GeneratedRegex(@"section_(?:start|end):\d+:[\w.\-]+(?:\[[^\]\r\n]*\])?\r?(?:\x1B\[0K)?")]
    private static partial Regex SectionMarkerPattern();

    /// <summary>Terminal titles and links (OSC), colors and cursor movement (CSI), and short two-part sequences.</summary>
    [GeneratedRegex(@"\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)|(?:\x1B\[|\u009B)[0-?]*[ -/]*[@-~]|\x1B[ -/]*[0-~]")]
    private static partial Regex EscapeSequencePattern();

    [GeneratedRegex(@"[\x00-\x08\x0B-\x1F\x7F-\x9F]")]
    private static partial Regex ControlCharacterPattern();
}

using System.Text;
using CodeReviewer.Secrets;

namespace CodeReviewer.Review;

/// <summary>
/// Builds redacted plain-text evidence. Every line of quoted material starts with a bar, so untrusted text can never
/// look like a heading, a field or a note of this application.
/// </summary>
internal sealed class EvidenceText(ISecretRedactor redactor)
{
    /// <summary>Starts a section, and is the preferred place to begin a new part.</summary>
    public const string SectionPrefix = "=== ";

    private const int MaxFieldLength = 2000;

    // Some agent tools cut long lines without a warning, so prose is wrapped.
    private const int WrapLength = 1000;

    private readonly List<string> _lines = [];

    public IReadOnlyList<string> Lines => _lines;

    public void Section(string title)
    {
        if (_lines.Count > 0)
        {
            _lines.Add(string.Empty);
        }

        _lines.Add(SectionPrefix + Clean(title));
    }

    public void Line(string text) => _lines.Add(Clean(text));

    /// <summary>Writes <c>name: value</c> on one line and skips an empty value.</summary>
    public void Field(string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            Line($"{name}: {value}");
        }
    }

    /// <summary>Writes one quoted value per line, for example paths.</summary>
    public void Items(IEnumerable<string> values)
    {
        foreach (string value in values)
        {
            _lines.Add("| " + Clean(value));
        }
    }

    /// <summary>Writes untrusted multi-line text and says so when it had to be shortened.</summary>
    public void Quote(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            _lines.Add("(empty)");
            return;
        }

        string clean = redactor.Redact(text).ReplaceLineEndings("\n").TrimEnd('\n');
        int length = SafeLength(clean, maxLength);
        foreach (string line in clean[..length].Split('\n'))
        {
            AppendQuoted(line);
        }

        if (length < clean.Length)
        {
            _lines.Add($"(Shortened: the first {length} of {clean.Length} characters are shown.)");
        }
    }

    private void AppendQuoted(string line)
    {
        string prefix = "| ";
        ReadOnlySpan<char> rest = RemoveControls(line);
        while (rest.Length > WrapLength)
        {
            int length = SafeLength(rest, WrapLength);
            _lines.Add($"{prefix}{rest[..length]}");
            rest = rest[length..];
            prefix = "|+";
        }

        _lines.Add($"{prefix}{rest}");
    }

    private string Clean(string text)
    {
        string clean = RemoveControls(redactor.Redact(text));
        int length = SafeLength(clean, MaxFieldLength);
        return length < clean.Length ? clean[..length] + "… (shortened)" : clean;
    }

    private static int SafeLength(ReadOnlySpan<char> text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text.Length;
        }

        return char.IsHighSurrogate(text[maxLength - 1]) ? maxLength - 1 : maxLength;
    }

    private static string RemoveControls(string text)
    {
        if (!text.Any(IsUnwanted))
        {
            return text;
        }

        StringBuilder result = new(text.Length);
        foreach (char character in text)
        {
            result.Append(IsUnwanted(character) ? ' ' : character);
        }

        return result.ToString();
    }

    private static bool IsUnwanted(char character) => char.IsControl(character) && character != '\t';
}

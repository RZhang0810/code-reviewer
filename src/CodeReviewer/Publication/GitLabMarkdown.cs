using System.Text;

namespace CodeReviewer.Publication;

/// <summary>Makes untrusted text safe to publish in GitLab Markdown.</summary>
public static class GitLabMarkdown
{
    private const string Special = @"\`*_{}[]()#+-.!|<>~$&@:^=/%""'";

    /// <summary>GitLab gives some fence languages an effect, including suggestions and diagrams.</summary>
    private static readonly HashSet<string> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        "bash", "c", "cpp", "cs", "csharp", "css", "diff", "go", "html", "ini", "java", "javascript", "js", "json",
        "markdown", "powershell", "ps1", "python", "razor", "rust", "sh", "sql", "text", "ts", "typescript", "xml", "yaml", "yml"
    };

    /// <summary>
    /// Escapes every Markdown, HTML, reference, mention and quick action character, so the text renders literally.
    /// Line breaks are kept and leading indentation is removed.
    /// </summary>
    public static string Escape(string? text, int maxLength = 4000)
    {
        StringBuilder result = new();
        bool previousBlank = false;
        foreach (string rawLine in Clean(text, maxLength).Split('\n'))
        {
            string line = rawLine.Trim();
            bool blank = line.Length == 0;
            if (blank && previousBlank)
            {
                continue;
            }

            if (result.Length > 0)
            {
                result.Append('\n');
            }

            AppendEscaped(result, line);
            previousBlank = blank;
        }

        return result.ToString().Trim();
    }

    /// <summary>Escapes text and joins it into one line, for table cells, headings and list items.</summary>
    public static string EscapeLine(string? text, int maxLength = 300)
    {
        string line = string.Join(' ', Clean(text, maxLength).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        StringBuilder result = new(line.Length + 16);
        AppendEscaped(result, line);
        return result.ToString();
    }

    /// <summary>Formats a short value as inline code. Not for table cells that may contain a pipe.</summary>
    public static string InlineCode(string? text, int maxLength = 300)
    {
        string line = string.Join(' ', Clean(text, maxLength).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length == 0)
        {
            return string.Empty;
        }

        string fence = new('`', LongestBacktickRun(line) + 1);
        string padding = line.StartsWith('`') || line.EndsWith('`') ? " " : string.Empty;
        return $"{fence}{padding}{line}{padding}{fence}";
    }

    /// <summary>Formats a fenced block that its content cannot close. Only allowed languages get a fence label.</summary>
    public static string CodeBlock(string? text, string language = "", int maxLength = 8000)
    {
        string content = Clean(text, maxLength).Trim('\n');
        string fence = new('`', Math.Max(3, LongestBacktickRun(content) + 1));
        string safeLanguage = new(language.Where(char.IsAsciiLetterOrDigit).ToArray());
        if (!Languages.Contains(safeLanguage))
        {
            safeLanguage = string.Empty;
        }

        IEnumerable<string> lines = content.Split('\n').Select(NeutralizeQuickAction);
        return $"{fence}{safeLanguage}\n{string.Join('\n', lines)}\n{fence}";
    }

    private static string NeutralizeQuickAction(string line) =>
        line.Length > 1 && line[0] == '/' && char.IsAsciiLetter(line[1]) ? " " + line : line;

    private static void AppendEscaped(StringBuilder result, string line)
    {
        foreach (char character in line)
        {
            if (Special.Contains(character))
            {
                result.Append('\\');
            }

            result.Append(character);
        }
    }

    private static string Clean(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string normalized = text.ReplaceLineEndings("\n");
        StringBuilder result = new(Math.Min(normalized.Length, maxLength));
        foreach (Rune rune in normalized.EnumerateRunes())
        {
            if (result.Length >= maxLength)
            {
                result.Append('…');
                break;
            }

            if (rune.Value == '\t')
            {
                result.Append("    ");
            }
            else if (rune.Value == '\n' || !IsHidden(rune))
            {
                result.Append(rune);
            }
        }

        return result.ToString();
    }

    private static bool IsHidden(Rune rune) =>
        Rune.IsControl(rune)
        || Rune.GetUnicodeCategory(rune) == System.Globalization.UnicodeCategory.Format;

    private static int LongestBacktickRun(string text)
    {
        int longest = 0;
        int current = 0;
        foreach (char character in text)
        {
            current = character == '`' ? current + 1 : 0;
            longest = Math.Max(longest, current);
        }

        return longest;
    }
}

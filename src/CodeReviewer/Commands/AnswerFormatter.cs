using System.Text;
using System.Text.RegularExpressions;
using CodeReviewer.Publication;

namespace CodeReviewer.Commands;

/// <summary>
/// Turns a model's answer into safe and readable GitLab Markdown. Only paragraphs, simple lists, inline code and code
/// blocks keep their meaning. Everything else is escaped, so links, mentions, HTML and quick actions stay plain text.
/// </summary>
internal static partial class AnswerFormatter
{
    private const int MaxAnswerLength = 10_000;
    private const int MaxReferences = 10;

    public static string Format(string answer)
    {
        string text = answer.ReplaceLineEndings("\n").Trim();
        bool shortened = text.Length > MaxAnswerLength;
        if (shortened)
        {
            text = text[..MaxAnswerLength];
        }

        List<string> blocks = ReadBlocks(text.Split('\n'));
        if (shortened)
        {
            blocks.Add("The answer was longer than I can post, so the end is missing.");
        }

        return string.Join("\n\n", blocks);
    }

    /// <summary>Lists the named places as code, or returns null when there are none.</summary>
    public static string? FormatReferences(IReadOnlyList<AnswerReference> references)
    {
        List<string> places = references
            .Where(reference => !string.IsNullOrWhiteSpace(reference.Path))
            .Select(reference => reference.Line is > 0 ? $"{reference.Path}:{reference.Line}" : $"{reference.Path}")
            .Distinct(StringComparer.Ordinal)
            .Take(MaxReferences)
            .Select(place => GitLabMarkdown.InlineCode(place))
            .ToList();
        return places.Count == 0 ? null : $"Sources: {string.Join(", ", places)}";
    }

    /// <summary>Each block is a paragraph, a list or a code block. The caller adds blank lines between them.</summary>
    private static List<string> ReadBlocks(string[] lines)
    {
        List<string> blocks = [];
        List<string> current = [];
        bool inList = false;
        int index = 0;
        while (index < lines.Length)
        {
            string line = lines[index].Trim();
            Match fence = CodeFence().Match(line);
            if (fence.Success)
            {
                Flush(blocks, current);
                index = ReadCode(lines, index + 1, fence, blocks);
                continue;
            }

            string? item = FormatListItem(line);
            bool startsNewBlock = line.Length == 0 || (item is not null) != inList;
            if (startsNewBlock)
            {
                Flush(blocks, current);
            }

            if (line.Length > 0)
            {
                current.Add(item ?? FormatInline(HeadingMarks().Replace(line, string.Empty)));
            }

            inList = item is not null;
            index++;
        }

        Flush(blocks, current);
        return blocks;
    }

    private static void Flush(List<string> blocks, List<string> lines)
    {
        string block = string.Join('\n', lines.Where(line => line.Length > 0));
        if (block.Length > 0)
        {
            blocks.Add(block);
        }

        lines.Clear();
    }

    /// <summary>Adds the code up to its closing fence and returns the index of the line after it.</summary>
    private static int ReadCode(string[] lines, int start, Match fence, List<string> blocks)
    {
        string marks = fence.Groups["marks"].Value;
        int end = start;
        while (end < lines.Length && !IsClosingFence(lines[end].Trim(), marks))
        {
            end++;
        }

        string code = string.Join('\n', lines[start..end]);
        if (!string.IsNullOrWhiteSpace(code))
        {
            blocks.Add(GitLabMarkdown.CodeBlock(code, fence.Groups["language"].Value, MaxAnswerLength));
        }

        return end + 1;
    }

    private static bool IsClosingFence(string line, string marks) =>
        line.Length >= marks.Length && line.All(character => character == marks[0]);

    private static string? FormatListItem(string line)
    {
        Match item = ListItem().Match(line);
        if (!item.Success)
        {
            return null;
        }

        string marker = item.Groups["number"].Success ? $"{item.Groups["number"].Value}." : "-";
        return $"{marker} {FormatInline(item.Groups["text"].Value)}";
    }

    private static string FormatInline(string line)
    {
        StringBuilder result = new(line.Length + 32);
        int textStart = 0;
        int index = 0;
        while (index < line.Length)
        {
            if (line[index] != '`')
            {
                index++;
                continue;
            }

            int marks = CodeSpan.RunLength(line, index);
            int end = CodeSpan.FindEnd(line, index);
            string code = end > index + marks ? line[(index + marks)..(end - marks)] : string.Empty;
            if (!string.IsNullOrWhiteSpace(code))
            {
                AppendText(result, line[textStart..index]);
                result.Append(GitLabMarkdown.InlineCode(code, MaxAnswerLength));
                textStart = end;
            }

            index = end;
        }

        AppendText(result, line[textStart..]);
        return result.ToString().Trim();
    }

    /// <summary>Escapes text next to inline code and keeps one space where the original had any.</summary>
    private static void AppendText(StringBuilder result, string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        string escaped = GitLabMarkdown.EscapeLine(text, MaxAnswerLength);
        if (char.IsWhiteSpace(text[0]))
        {
            result.Append(' ');
        }

        result.Append(escaped);
        if (escaped.Length > 0 && char.IsWhiteSpace(text[^1]))
        {
            result.Append(' ');
        }
    }

    [GeneratedRegex(@"^(?<marks>`{3,}|~{3,})\s*(?<language>[A-Za-z0-9#+-]*)[^`]*$")]
    private static partial Regex CodeFence();

    [GeneratedRegex(@"^(?:[-*+•]|(?<number>\d{1,3})[.)])\s+(?<text>\S.*)$")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^#{1,6}\s+")]
    private static partial Regex HeadingMarks();
}

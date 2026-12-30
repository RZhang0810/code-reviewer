using System.Text;

namespace CodeReviewer.Commands;

/// <summary>
/// Separates the text a person wrote from quoted, code and hidden parts of a GitLab comment. It covers <c>&gt;</c>
/// quotes, <c>&gt;&gt;&gt;</c> quote blocks, fenced and indented code and HTML comments. Use one instance per comment.
/// </summary>
internal sealed class CommentScanner
{
    /// <summary>Anyone can post a comment, so the work per comment is bounded. No real command is this long.</summary>
    private const int MaxLength = 100_000;
    private const string QuoteFence = ">>>";
    private const string CommentStart = "<!--";
    private const string CommentEnd = "-->";

    private string? _codeFence;
    private bool _inQuoteBlock;
    private bool _inHtmlComment;
    private bool _inParagraph;

    public static IReadOnlyList<CommentLine> Scan(string body)
    {
        CommentScanner scanner = new();
        string text = body.Length > MaxLength ? body[..MaxLength] : body;
        return text.ReplaceLineEndings("\n").Split('\n').Select(scanner.Classify).ToList();
    }

    private CommentLine Classify(string line)
    {
        if (_inHtmlComment)
        {
            return ReadText(line);
        }

        if (_codeFence is not null)
        {
            if (IsClosingFence(line, _codeFence))
            {
                _codeFence = null;
            }

            return new CommentLine(CommentLineKind.Code, line);
        }

        if (_inQuoteBlock)
        {
            _inQuoteBlock = line.TrimEnd() != QuoteFence;
            return new CommentLine(CommentLineKind.Quote, line);
        }

        return ReadOutsideBlock(line);
    }

    private CommentLine ReadOutsideBlock(string line)
    {
        // Four spaces continue a paragraph, but start code everywhere else.
        if (!_inParagraph && !string.IsNullOrWhiteSpace(line) && Indentation(line) >= 4)
        {
            return new CommentLine(CommentLineKind.Code, line);
        }

        string content = line.TrimStart();
        if (content.StartsWith('>'))
        {
            // A quote block that is never closed hides the rest of the comment, so no command runs by accident.
            _inQuoteBlock = line.TrimEnd() == QuoteFence;
            _inParagraph = false;
            return new CommentLine(CommentLineKind.Quote, line);
        }

        _codeFence = FindOpeningFence(content);
        if (_codeFence is not null)
        {
            _inParagraph = false;
            return new CommentLine(CommentLineKind.Code, line);
        }

        return ReadText(line);
    }

    private CommentLine ReadText(string line)
    {
        string visible = RemoveHtmlComments(line);
        _inParagraph = !string.IsNullOrWhiteSpace(visible);
        return new CommentLine(CommentLineKind.Text, visible);
    }

    private string RemoveHtmlComments(string line)
    {
        StringBuilder visible = new(line.Length);
        int index = 0;
        while (index < line.Length)
        {
            if (_inHtmlComment)
            {
                int end = line.IndexOf(CommentEnd, index, StringComparison.Ordinal);
                if (end < 0)
                {
                    break;
                }

                // The space keeps the words on both sides apart.
                visible.Append(' ');
                _inHtmlComment = false;
                index = end + CommentEnd.Length;
            }
            else if (line[index] == '`')
            {
                int end = CodeSpan.FindEnd(line, index);
                visible.Append(line, index, end - index);
                index = end;
            }
            else if (string.CompareOrdinal(line, index, CommentStart, 0, CommentStart.Length) == 0)
            {
                _inHtmlComment = true;
                index += CommentStart.Length;
            }
            else
            {
                visible.Append(line[index]);
                index++;
            }
        }

        return visible.ToString();
    }

    private static string? FindOpeningFence(string content)
    {
        if (content.Length == 0 || content[0] is not ('`' or '~'))
        {
            return null;
        }

        int length = content.Length - content.TrimStart(content[0]).Length;
        bool isInlineCode = content[0] == '`' && content.IndexOf('`', length) >= 0;
        return length >= 3 && !isInlineCode ? content[..length] : null;
    }

    private static bool IsClosingFence(string line, string fence)
    {
        string content = line.Trim();
        return Indentation(line) < 4
            && content.Length >= fence.Length
            && content.All(character => character == fence[0]);
    }

    private static int Indentation(string line)
    {
        int width = 0;
        foreach (char character in line)
        {
            if (character == '\t')
            {
                width += 4;
            }
            else if (character == ' ')
            {
                width++;
            }
            else
            {
                break;
            }
        }

        return width;
    }
}

using System.Text.RegularExpressions;

namespace CodeReviewer.Commands;

/// <summary>
/// Finds a command addressed to the bot. The rule is deliberately simple: the first line of the comment that is not
/// blank, quoted, code or hidden must start with the mention. A mention anywhere else is conversation, not a command.
/// </summary>
internal static partial class MentionParser
{
    private static readonly char[] Separators = [' ', '\t', '\u00A0', ',', ':', ';', '.', '-', '–', '—'];

    /// <summary>Returns null when the comment does not address the bot under one of its names.</summary>
    public static AddressedComment? Parse(string body, IReadOnlyList<string> names)
    {
        List<CommentLine> lines = CommentScanner.Scan(body).SkipWhile(line => !line.HasText).ToList();
        if (lines.Count == 0 || AfterMention(lines[0].Text.TrimStart(), names) is not string rest)
        {
            return null;
        }

        rest = rest.TrimStart(Separators);
        bool fresh = FreshWord().IsMatch(rest);
        if (fresh)
        {
            rest = rest["fresh".Length..].TrimStart(Separators);
        }

        IEnumerable<CommentLine> later = lines.Skip(1);
        string instruction = Join(rest, later.Where(line => line.Kind == CommentLineKind.Text));
        return new AddressedComment(instruction, Join(rest, later), fresh);
    }

    /// <summary>The bot's real username first, then the optional text alias, both without the leading @.</summary>
    public static IReadOnlyList<string> GetNames(ProjectContext project)
    {
        string alias = (project.Settings.TextAlias ?? string.Empty).Trim().TrimStart('@');
        return alias.Length == 0 ? [project.Bot.Username] : [project.Bot.Username, alias];
    }

    private static string Join(string first, IEnumerable<CommentLine> later) =>
        string.Join('\n', later.Select(line => line.Text).Prepend(first)).Trim();

    private static string? AfterMention(string text, IReadOnlyList<string> names)
    {
        if (!text.StartsWith('@'))
        {
            return null;
        }

        foreach (string name in names)
        {
            int end = name.Length + 1;
            if (text.Length >= end
                && text.AsSpan(1, name.Length).Equals(name, StringComparison.OrdinalIgnoreCase)
                && IsMentionEnd(text, end))
            {
                return text[end..];
            }
        }

        return null;
    }

    /// <summary>
    /// GitLab usernames may contain letters, digits, underscores, dashes and dots, so <c>@bot-two</c> and
    /// <c>@bot.two</c> are other accounts. A username cannot end with a dot, so <c>@bot.</c> ends a sentence.
    /// A slash makes it a group path, and an apostrophe makes it a remark about the bot.
    /// </summary>
    private static bool IsMentionEnd(string text, int index)
    {
        if (index == text.Length)
        {
            return true;
        }

        if (text[index] is '/' or '@' or '\'' or '’')
        {
            return false;
        }

        int end = index;
        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '_' or '-' or '.'))
        {
            end++;
        }

        return text.AsSpan(index, end - index).Trim('.').IsEmpty;
    }

    [GeneratedRegex(@"^fresh(?![\w/\\-]|\.\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FreshWord();
}

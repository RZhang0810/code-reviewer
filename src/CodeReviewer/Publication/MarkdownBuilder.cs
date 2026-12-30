using System.Text;

namespace CodeReviewer.Publication;

/// <summary>Builds Markdown from blocks separated by one blank line. It never escapes: callers pass safe text.</summary>
internal sealed class MarkdownBuilder
{
    private readonly StringBuilder _text = new();

    public int Length => _text.Length;

    public void Block(string block)
    {
        if (block.Length == 0)
        {
            return;
        }

        if (_text.Length > 0)
        {
            _text.Append("\n\n");
        }

        _text.Append(block);
    }

    public void Heading(int level, string text) => Block($"{new string('#', level)} {text}");

    public void List(IEnumerable<string> items) => Block(string.Join('\n', items.Select(item => $"- {item}")));

    /// <summary>Adds an introduced list and says how many items were left out. Adds nothing for an empty list.</summary>
    public void List<T>(string introduction, IReadOnlyList<T> items, int limit, Func<T, string> render)
    {
        if (items.Count == 0)
        {
            return;
        }

        IEnumerable<string> lines = items.Take(limit).Select(render);
        if (items.Count > limit)
        {
            lines = lines.Append($"{items.Count - limit} more");
        }

        Block(introduction);
        List(lines);
    }

    public void Table(IReadOnlyList<string> headers, IEnumerable<string[]> rows)
    {
        IEnumerable<string> lines = rows
            .Select(FormatRow)
            .Prepend(FormatRow(headers.Select(_ => "---")))
            .Prepend(FormatRow(headers));
        Block(string.Join('\n', lines));
    }

    /// <summary>Adds a collapsed section. GitLab renders Markdown inside only when blank lines surround it.</summary>
    public void Details(string summary, Action<MarkdownBuilder> addContent)
    {
        MarkdownBuilder content = new();
        addContent(content);
        if (content.Length > 0)
        {
            Block($"<details>\n<summary>{summary}</summary>\n\n{content}\n\n</details>");
        }
    }

    public override string ToString() => _text.ToString();

    private static string FormatRow(IEnumerable<string> cells) => $"| {string.Join(" | ", cells)} |";
}

using System.Globalization;
using CodeReviewer.Hosting;
using CodeReviewer.Terminal;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace CodeReviewer.Dashboard;

/// <summary>The scrollable full log. Long entries wrap, so nothing is cut here.</summary>
internal sealed class LogPage
{
    private const int TimeColumns = 10;
    private const int SymbolColumns = 2;
    private const int FrameColumns = 6;
    private const int FrameLines = 7;

    private int _rowsFromEnd;
    private int _pageSize = 1;
    private bool _onlyProblems;

    public void Reset()
    {
        _rowsFromEnd = 0;
        _onlyProblems = false;
    }

    public void Handle(ConsoleKey key)
    {
        if (key == ConsoleKey.W)
        {
            _onlyProblems = !_onlyProblems;
            _rowsFromEnd = 0;
            return;
        }

        _rowsFromEnd = Scroll(key);
    }

    private int Scroll(ConsoleKey key) => key switch
    {
        ConsoleKey.UpArrow => _rowsFromEnd + 1,
        ConsoleKey.DownArrow => _rowsFromEnd - 1,
        ConsoleKey.PageUp => _rowsFromEnd + _pageSize,
        ConsoleKey.PageDown => _rowsFromEnd - _pageSize,
        ConsoleKey.Home => int.MaxValue / 2,
        ConsoleKey.End => 0,
        _ => _rowsFromEnd
    };

    public IRenderable Render(IReadOnlyList<LogLine> log, int width, int height)
    {
        _pageSize = Math.Max(1, height - FrameLines);
        IEnumerable<LogLine> entries = _onlyProblems ? log.Where(line => line.Level >= LogLevel.Warning) : log;
        List<Row> rows = Wrap(entries, Math.Max(20, width - TimeColumns - SymbolColumns - FrameColumns));
        _rowsFromEnd = Math.Clamp(_rowsFromEnd, 0, Math.Max(0, rows.Count - _pageSize));
        IEnumerable<Row> visible = rows.SkipLast(_rowsFromEnd).TakeLast(_pageSize);
        string position = _rowsFromEnd == 0 ? "newest entries" : $"{_rowsFromEnd} lines below";
        string filter = _onlyProblems ? $"only problems {Symbols.Dot} " : string.Empty;
        return new Rows(
            Text.Empty,
            Widgets.Box("Log", filter + position, RenderRows(visible)),
            Text.Empty,
            Widgets.Parts(
                ($"  {Symbols.Arrows}  PgUp PgDn  Home End", Palette.Title),
                (" scroll     ", Palette.Muted),
                ("W", Palette.Title),
                (_onlyProblems ? " all entries     " : " only problems     ", Palette.Muted),
                ("L", Palette.Title),
                (" back", Palette.Muted)));
    }

    private Grid RenderRows(IEnumerable<Row> rows)
    {
        Grid grid = new() { Expand = true };
        grid.AddColumn(Widgets.Column(TimeColumns - 2, rightPadding: 2));
        grid.AddColumn(Widgets.Column(SymbolColumns - 1, rightPadding: 1));
        grid.AddColumn(Widgets.Column());
        int count = 0;
        foreach (Row row in rows)
        {
            Style? style = LogStyle.Get(row.Level);

            // Only the first line of a wrapped entry has a time and a symbol.
            string symbol = row.Time.Length == 0 ? string.Empty : LogStyle.GetSymbol(row.Level);
            grid.AddRow(Widgets.Muted(row.Time), Widgets.Line(symbol, style), Widgets.Line(row.Text, style));
            count++;
        }

        for (; count < _pageSize; count++)
        {
            grid.AddRow(Text.Empty, Text.Empty, Text.Empty);
        }

        return grid;
    }

    private static List<Row> Wrap(IEnumerable<LogLine> log, int width)
    {
        List<Row> rows = [];
        foreach (LogLine line in log)
        {
            string time = line.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            string rest = line.Text;
            do
            {
                int length = FindBreak(rest, width);
                rows.Add(new Row(time, line.Level, rest[..length]));
                rest = rest[length..].TrimStart();
                time = string.Empty;
            }
            while (rest.Length > 0);
        }

        return rows;
    }

    /// <summary>Breaks after a space when there is one in the second half of the line.</summary>
    private static int FindBreak(string text, int width)
    {
        if (text.Length <= width)
        {
            return text.Length;
        }

        int space = text.LastIndexOf(' ', width);
        return space > width / 2 ? space : width;
    }

    private sealed record Row(string Time, LogLevel Level, string Text);
}

using CodeReviewer.Terminal;
using Spectre.Console;

namespace CodeReviewer.Cli;

/// <summary>Prints rows with aligned columns, with borders and colors for a person at the console.</summary>
internal static class TextTable
{
    private const int Gap = 2;

    public static void Write(TextWriter output, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (ReferenceEquals(output, Console.Out) && InteractiveTerminal.IsAvailable)
        {
            WriteStyled(headers, rows);
            return;
        }

        int[] widths = headers
            .Select((header, column) => rows.Select(row => row[column].Length).Append(header.Length).Max())
            .ToArray();
        WriteRow(output, headers, widths);
        foreach (IReadOnlyList<string> row in rows)
        {
            WriteRow(output, row, widths);
        }
    }

    private static void WriteStyled(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        Table table = new() { Border = TableBorder.Rounded, BorderStyle = Palette.Line };
        for (int column = 0; column < headers.Count; column++)
        {
            // When the window is narrow, only headings that are longer than their values wrap.
            string header = headers[column];
            bool canWrap = header.Contains(' ') && rows.All(row => row[column].Length < header.Length);
            table.AddColumn(new TableColumn(new Text(header, Palette.Title)) { NoWrap = !canWrap });
        }

        foreach (IReadOnlyList<string> row in rows)
        {
            table.AddRow(row.Select(cell => new Text(cell, GetStyle(cell))));
        }

        AnsiConsole.Write(table);
    }

    /// <summary>Leads the eye to what is missing or turned off.</summary>
    private static Style? GetStyle(string cell) => cell switch
    {
        "missing" => Palette.Caution,
        "no" => Palette.Muted,
        _ => (Style?)null
    };

    private static void WriteRow(TextWriter output, IReadOnlyList<string> row, int[] widths) =>
        output.WriteLine(string.Concat(row.Select((cell, column) => cell.PadRight(widths[column] + Gap))).TrimEnd());
}

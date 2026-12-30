using System.Globalization;
using System.Text;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace CodeReviewer.Terminal;

/// <summary>Building blocks shared by the console screens. Text is never interpreted as markup.</summary>
internal static class Widgets
{
    private const int MaxProjectLength = 36;

    /// <summary>One line of text that is cut with an ellipsis instead of wrapping.</summary>
    public static StyledLine Line(string? text, Style? style = null) => new([(Clean(text), style)]);

    public static StyledLine Muted(string? text) => Line(text, Palette.Muted);

    /// <summary>Joins differently styled parts on one line.</summary>
    public static StyledLine Parts(params (string Text, Style? Style)[] parts) =>
        new(parts.Select(part => (Clean(part.Text), part.Style)));

    /// <summary>A full-width row with one part on the left and one on the right.</summary>
    /// <param name="rightWidth">Keeps this space for the right part when the left one is long.</param>
    public static Grid Spread(IRenderable left, IRenderable right, int? rightWidth = null)
    {
        Grid row = new() { Expand = true };
        row.AddColumn(Column(rightPadding: 2));
        row.AddColumn(Column(rightWidth, alignment: Justify.Right));
        row.AddRow(left, right);
        return row;
    }

    public static GridColumn Column(int? width = null, int rightPadding = 0, Justify alignment = Justify.Left) => new()
    {
        Width = width,
        Alignment = alignment,
        Padding = new Padding(0, 0, rightPadding, 0)
    };

    /// <summary>A rounded box with a title and an optional short note next to it.</summary>
    public static Panel Box(string title, string? note, IRenderable content)
    {
        string header = $"[bold #{Palette.Heading.ToHex()}] {Markup.Escape(Clean(title))} [/]";
        if (!string.IsNullOrEmpty(note))
        {
            header += $"[#{Palette.Muted.ToHex()}]{Markup.Escape(Clean(note))} [/]";
        }

        return new Panel(content)
        {
            Header = new PanelHeader(header),
            Border = BoxBorder.Rounded,
            BorderStyle = Palette.Line,
            Padding = new Padding(2, 0, 2, 0),
            Expand = true
        };
    }

    /// <summary>The application name on the left and the state on the right.</summary>
    public static IRenderable Banner(params (string Text, Style? Style)[] state) =>
        Spread(Parts(($"  {Symbols.Logo} CODE REVIEWER", Palette.Title)), Parts(state));

    /// <summary>A state with an optional note.</summary>
    public static IRenderable Banner(string symbol, Color color, string state, string? note = null) =>
        Banner((symbol + " ", color), (state, Palette.Strong), ($"  {note}".TrimEnd() + " ", Palette.Muted));

    /// <summary>A project with a merge request number, padded to line up with others.</summary>
    public static (string Text, Style? Style)[] MergeRequest(string project, long iid, int width = 0)
    {
        // The number matters more than the end of a very long name.
        string name = project.Length > MaxProjectLength ? project[..(MaxProjectLength - 3)] + "..." : project;
        string number = string.Create(CultureInfo.InvariantCulture, $" !{iid}");
        return
        [
            (name, Palette.Project),
            (number, Palette.Strong),
            (new string(' ', Math.Max(0, width - name.Length - number.Length)), null)
        ];
    }

    /// <summary>Shows finished units of work. Use it only when both numbers are known.</summary>
    public static (string Text, Style? Style)[] Bar(int done, int total, int width)
    {
        int filled = total <= 0 ? 0 : Math.Clamp(done * width / total, 0, width);
        return
        [
            (string.Concat(Enumerable.Repeat(Symbols.BarDone, filled)), Palette.Accent),
            (string.Concat(Enumerable.Repeat(Symbols.BarLeft, width - filled)), Palette.Line)
        ];
    }

    /// <summary>A rough age, such as "8m ago".</summary>
    public static string Ago(TimeSpan age) => age switch
    {
        { TotalMinutes: < 1 } => "just now",
        { TotalHours: < 1 } => string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalMinutes}m ago"),
        { TotalDays: < 1 } => string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalHours}h ago"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalDays}d ago")
    };

    /// <summary>For example "1 finding" or "2 findings".</summary>
    public static string Count(int count, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");

    public static string Duration(TimeSpan value)
    {
        TimeSpan time = value < TimeSpan.Zero ? TimeSpan.Zero : value;
        return time.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours}h {time.Minutes:00}m")
            : time.TotalMinutes >= 1
                ? string.Create(CultureInfo.InvariantCulture, $"{time.Minutes}m {time.Seconds:00}s")
                : string.Create(CultureInfo.InvariantCulture, $"{time.Seconds}s");
    }

    /// <summary>Control characters could move the cursor or change the terminal, so they never reach the screen.</summary>
    private static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Any(IsUnsafe))
        {
            return text ?? string.Empty;
        }

        StringBuilder result = new(text.Length);
        foreach (char character in text)
        {
            result.Append(IsUnsafe(character) ? ' ' : character);
        }

        return result.ToString();
    }

    private static bool IsUnsafe(char character) =>
        char.IsControl(character) || char.GetUnicodeCategory(character) == UnicodeCategory.Format;
}

using System.Text;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace CodeReviewer.Terminal;

/// <summary>
/// Exactly one line of styled text. It is cut with an ellipsis when space is short, because a line that wraps would push
/// the rest of a screen out of the window.
/// </summary>
internal sealed class StyledLine : Renderable
{
    private const int MinimumWidth = 4;

    private readonly List<Segment> _segments = [];
    private readonly int _width;

    public StyledLine(IEnumerable<(string Text, Style? Style)> parts)
    {
        foreach ((string text, Style? style) in parts)
        {
            if (text.Length > 0)
            {
                _segments.Add(new Segment(text, style ?? Style.Plain));
            }
        }

        _width = _segments.Sum(segment => segment.CellCount());
    }

    protected override Measurement Measure(RenderOptions options, int maxWidth) =>
        new(Math.Min(Math.Min(_width, MinimumWidth), maxWidth), Math.Min(_width, maxWidth));

    protected override IEnumerable<Segment> Render(RenderOptions options, int maxWidth)
    {
        if (_width == 0)
        {
            return [new Segment(string.Empty)];
        }

        if (_width > maxWidth)
        {
            return Cut(maxWidth, options.Unicode ? "…" : ".");
        }

        // Columns pass their alignment on, and each element has to apply it itself.
        return options.Justification == Justify.Right && _width < maxWidth
            ? _segments.Prepend(new Segment(new string(' ', maxWidth - _width)))
            : _segments;
    }

    private List<Segment> Cut(int maxWidth, string ellipsis)
    {
        List<Segment> result = [];
        int left = maxWidth - 1;
        foreach (Segment segment in _segments)
        {
            int width = segment.CellCount();
            if (width <= left)
            {
                result.Add(segment);
                left -= width;
                continue;
            }

            result.Add(new Segment(TakeCells(segment.Text, left) + ellipsis, segment.Style));
            break;
        }

        return result;
    }

    /// <summary>Counts screen cells, because some characters are two cells wide.</summary>
    private static string TakeCells(string text, int cells)
    {
        StringBuilder result = new();
        foreach (Rune rune in text.EnumerateRunes())
        {
            string character = rune.ToString();
            cells -= new Segment(character).CellCount();
            if (cells < 0)
            {
                break;
            }

            result.Append(character);
        }

        return result.ToString();
    }
}

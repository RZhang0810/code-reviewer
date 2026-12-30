using CodeReviewer.Terminal;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace CodeReviewer.Menu;

/// <summary>Lets a person choose with the arrow keys and Enter, or with the key of an item.</summary>
internal static class MenuPicker
{
    /// <summary>Returns null after Esc. Throws <see cref="OperationCanceledException"/> after Ctrl+C.</summary>
    public static MenuItem<T>? Choose<T>(IReadOnlyList<MenuItem<T>> items, int selected, CancellationToken cancellationToken)
    {
        ConsoleKeys.DiscardPending();
        int width = items.Max(item => item.Title.Length) + 4;
        return AnsiConsole.Live(Render(items, selected, width)).AutoClear(true).Start(context =>
        {
            context.Refresh();
            while (true)
            {
                ConsoleKeyInfo key = ConsoleKeys.Wait(cancellationToken);
                if (items.FirstOrDefault(item => char.ToUpperInvariant(key.KeyChar) == item.Key) is { } direct)
                {
                    return direct;
                }

                switch (key.Key)
                {
                    case ConsoleKey.Enter:
                        return items[selected];
                    case ConsoleKey.Escape:
                        return null;
                    case ConsoleKey.UpArrow:
                        selected = (selected + items.Count - 1) % items.Count;
                        break;
                    case ConsoleKey.DownArrow:
                        selected = (selected + 1) % items.Count;
                        break;
                    case ConsoleKey.Home:
                        selected = 0;
                        break;
                    case ConsoleKey.End:
                        selected = items.Count - 1;
                        break;
                }

                context.UpdateTarget(Render(items, selected, width));
            }
        });
    }

    private static IRenderable Render<T>(IReadOnlyList<MenuItem<T>> items, int selected, int width)
    {
        List<IRenderable> lines = [];
        for (int index = 0; index < items.Count; index++)
        {
            lines.Add(RenderItem(items[index], index == selected, width));
        }

        lines.Add(Text.Empty);
        lines.Add(Widgets.Muted($"  {Symbols.Arrows} to move {Symbols.Dot} Enter to choose {Symbols.Dot} or press the key shown"));
        return new Rows(lines);
    }

    private static StyledLine RenderItem<T>(MenuItem<T> item, bool selected, int width)
    {
        string title = item.Title.PadRight(width);
        return selected
            ? Widgets.Parts(($"  {Symbols.Pointer} {item.Key}  {title}", Palette.Title), (item.Description, null))
            : Widgets.Parts(($"    {item.Key}  ", Palette.Muted), (title, null), (item.Description, Palette.Muted));
    }
}

namespace CodeReviewer.Commands;

/// <summary>Finds Markdown inline code.</summary>
internal static class CodeSpan
{
    /// <summary>
    /// Returns the index after the inline code that starts at <paramref name="start"/>. When the code is never closed,
    /// returns the index after its opening backticks, because Markdown then shows them as text.
    /// </summary>
    public static int FindEnd(string line, int start)
    {
        int length = RunLength(line, start);
        int index = start + length;
        while (index < line.Length)
        {
            int run = RunLength(line, index);
            if (run == length)
            {
                return index + run;
            }

            index += Math.Max(run, 1);
        }

        return start + length;
    }

    public static int RunLength(string line, int start)
    {
        int end = start;
        while (end < line.Length && line[end] == '`')
        {
            end++;
        }

        return end - start;
    }
}

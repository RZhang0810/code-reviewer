using System.Text;
using CodeReviewer.Secrets;

namespace CodeReviewer.Checkout;

/// <summary>Redacts each file separately, keeping line feeds and limiting the size of each part.</summary>
internal sealed class PatchRedactor(ISecretRedactor redactor)
{
    private const string FileHeader = "\ndiff --git ";
    private const int PreferredPartLength = 1024 * 1024;
    private const int MaxPartLength = 8 * PreferredPartLength;

    /// <summary>Returns the number of file sections and the zero-based indices affected by a timeout.</summary>
    public async Task<(int Count, IReadOnlySet<int> TimedOut)> CopyAsync(
        string patchFile,
        TextWriter destination,
        CancellationToken cancellationToken)
    {
        using StreamReader reader = new(patchFile, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
        char[] buffer = new char[65536];
        StringBuilder pending = new();
        HashSet<int> timedOut = [];
        int section = 0;
        int nextCut = PreferredPartLength;
        while (true)
        {
            int read = await reader.ReadAsync(buffer, cancellationToken);
            pending.Append(buffer, 0, read);
            if (read > 0 && pending.Length < nextCut)
            {
                continue;
            }

            string text = pending.ToString();
            int start = 0;
            int header;
            while ((header = text.IndexOf(FileHeader, start, StringComparison.Ordinal)) >= 0)
            {
                await WritePartAsync(text[start..(header + 1)], section, timedOut, destination, cancellationToken);
                section++;
                start = header + 1;
            }

            if (read == 0)
            {
                await WritePartAsync(text[start..], section, timedOut, destination, cancellationToken);
                return (reader.BaseStream.Length == 0 ? 0 : section + 1, timedOut);
            }

            if (text.Length - start >= MaxPartLength)
            {
                // Keep the last LF with a possible partial header for the next read.
                int lineFeed = text.LastIndexOf('\n');
                int cut = lineFeed > start ? lineFeed : text.Length;
                await WritePartAsync(text[start..cut], section, timedOut, destination, cancellationToken);
                start = cut;
            }

            pending.Remove(0, start);
            nextCut = Math.Clamp(pending.Length * 2, PreferredPartLength, MaxPartLength);
        }
    }

    private async Task WritePartAsync(
        string text,
        int section,
        HashSet<int> timedOut,
        TextWriter destination,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string clean = redactor.Redact(text, out bool timeout);
        if (timeout)
        {
            timedOut.Add(section);
        }

        await destination.WriteAsync(clean.AsMemory(), cancellationToken);
    }
}

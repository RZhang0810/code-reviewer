using System.Text;

namespace CodeReviewer.Processes;

/// <summary>
/// Reads one child stream to its end. It accepts bytes up to the limit and keeps draining after it, so a child never
/// blocks on a full pipe.
/// </summary>
internal sealed class OutputPump(Stream stream, long maxBytes, bool capture, Action<string>? onLine)
{
    private const int BufferSize = 16 * 1024;
    private const char ByteOrderMark = '\uFEFF';

    private readonly Lock _gate = new();
    private readonly StringBuilder _captured = new();
    private readonly StringBuilder _line = new();
    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
    private readonly char[] _characters = new char[Encoding.UTF8.GetMaxCharCount(BufferSize)];
    private bool _started;
    private volatile bool _truncated;
    private volatile bool _interrupted;

    /// <summary>Whether bytes were dropped because of the limit.</summary>
    public bool Truncated => _truncated;

    /// <summary>Tells the pump that the process is being stopped, so an unfinished last line is not a complete one.</summary>
    public void MarkInterrupted() => _interrupted = true;

    /// <summary>The captured text so far. It is complete once <see cref="Run"/> has returned.</summary>
    public string GetText()
    {
        lock (_gate)
        {
            return _captured.ToString();
        }
    }

    /// <summary>Blocks until the stream ends. It runs on its own thread, because reads from a process pipe are blocking.</summary>
    public void Run()
    {
        using (stream)
        {
            byte[] buffer = new byte[BufferSize];
            long remaining = maxBytes;
            int count;
            while ((count = Read(buffer)) > 0)
            {
                int accepted = (int)Math.Min(count, Math.Max(remaining, 0));
                remaining -= accepted;
                if (accepted < count)
                {
                    _truncated = true;
                }

                if (accepted > 0)
                {
                    Accept(buffer.AsSpan(0, accepted), flush: false);
                }
            }

            Accept([], flush: true);
            DeliverLastLine();
        }
    }

    private int Read(byte[] buffer)
    {
        try
        {
            return stream.Read(buffer, 0, buffer.Length);
        }
        catch (IOException)
        {
            // The pipe broke because the process tree was ended. Everything before that was read.
            return 0;
        }
    }

    private void Accept(ReadOnlySpan<byte> bytes, bool flush)
    {
        int count = _decoder.GetChars(bytes, _characters, flush);
        ReadOnlySpan<char> text = _characters.AsSpan(0, count);
        if (!_started && text.Length > 0)
        {
            _started = true;
            text = text[0] == ByteOrderMark ? text[1..] : text;
        }

        if (capture)
        {
            lock (_gate)
            {
                _captured.Append(text);
            }
        }

        if (onLine is not null)
        {
            SplitLines(text, onLine);
        }
    }

    private void SplitLines(ReadOnlySpan<char> text, Action<string> deliver)
    {
        int end;
        while ((end = text.IndexOf('\n')) >= 0)
        {
            _line.Append(text[..end]);
            deliver(TakeLine());
            text = text[(end + 1)..];
        }

        _line.Append(text);
    }

    private void DeliverLastLine()
    {
        // A line that was cut by the limit or by a forced stop is not complete, so it is not delivered.
        if (onLine is not null && _line.Length > 0 && !_truncated && !_interrupted)
        {
            onLine(TakeLine());
        }
    }

    private string TakeLine()
    {
        if (_line.Length > 0 && _line[^1] == '\r')
        {
            _line.Length--;
        }

        string line = _line.ToString();
        _line.Clear();
        return line;
    }
}

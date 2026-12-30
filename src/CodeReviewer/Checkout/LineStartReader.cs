namespace CodeReviewer.Checkout;

/// <summary>
/// Reads the first bytes of each line of a file. Lines end only at a line feed, as in Git and GitLab, so a lone carriage
/// return does not shift line numbers. Memory use does not depend on the length of a line.
/// </summary>
internal sealed class LineStartReader(Stream stream)
{
    private const int MaxStartLength = 256;

    private readonly byte[] _buffer = new byte[81920];
    private readonly byte[] _start = new byte[MaxStartLength];
    private int _position;
    private int _length;
    private int _startLength;

    /// <summary>The beginning of the current line without its line feed.</summary>
    public ReadOnlySpan<byte> Start => _start.AsSpan(0, _startLength);

    /// <summary>Moves to the next line. Returns false at the end of the file.</summary>
    public async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        _startLength = 0;
        bool any = false;
        while (true)
        {
            if (_position == _length)
            {
                _position = 0;
                _length = await stream.ReadAsync(_buffer, cancellationToken);
                if (_length == 0)
                {
                    return any;
                }
            }

            any = true;
            if (TakeUntilLineFeed())
            {
                return true;
            }
        }
    }

    private bool TakeUntilLineFeed()
    {
        ReadOnlySpan<byte> available = _buffer.AsSpan(_position, _length - _position);
        int lineFeed = available.IndexOf((byte)'\n');
        ReadOnlySpan<byte> part = lineFeed < 0 ? available : available[..lineFeed];
        int kept = Math.Min(part.Length, MaxStartLength - _startLength);
        part[..kept].CopyTo(_start.AsSpan(_startLength));
        _startLength += kept;
        _position += lineFeed < 0 ? available.Length : lineFeed + 1;
        return lineFeed >= 0;
    }
}

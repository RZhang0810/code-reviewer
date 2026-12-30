namespace CodeReviewer.GitLab;

/// <summary>Keeps the last bytes of a stream in a fixed amount of memory.</summary>
internal sealed class TailBuffer(int capacity)
{
    private readonly byte[] _bytes = new byte[capacity];
    private int _next;
    private long _total;

    /// <summary>True when earlier bytes were dropped.</summary>
    public bool IsTruncated => _total > _bytes.Length;

    public void Append(ReadOnlySpan<byte> data)
    {
        _total += data.Length;
        if (data.Length > _bytes.Length)
        {
            data = data[^_bytes.Length..];
        }

        int untilEnd = Math.Min(data.Length, _bytes.Length - _next);
        data[..untilEnd].CopyTo(_bytes.AsSpan(_next));
        data[untilEnd..].CopyTo(_bytes);
        _next = (_next + data.Length) % _bytes.Length;
    }

    /// <summary>Returns the kept bytes in their original order.</summary>
    public byte[] ToArray() => _total < _bytes.Length
        ? _bytes[.._next]
        : [.. _bytes.AsSpan(_next), .. _bytes.AsSpan(0, _next)];
}

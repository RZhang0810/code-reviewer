namespace CodeReviewer.GitLab;

internal static class BoundedContent
{
    private const int ChunkBytes = 81920;

    /// <summary>
    /// Reads a whole body. Throws <see cref="ResponseTooLargeException"/> once the decompressed size passes the limit.
    /// </summary>
    public static async Task<ReadOnlyMemory<byte>> ReadAsync(
        HttpContent content,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > maximumBytes)
        {
            throw new ResponseTooLargeException(maximumBytes);
        }

        await using Stream stream = await content.ReadAsStreamAsync(cancellationToken);
        using MemoryStream body = new();
        byte[] chunk = new byte[ChunkBytes];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (body.Length + read > maximumBytes)
            {
                throw new ResponseTooLargeException(maximumBytes);
            }

            body.Write(chunk, 0, read);
        }

        return body.GetBuffer().AsMemory(0, (int)body.Length);
    }
}

namespace CodeReviewer.Webhooks;

/// <param name="Content">The exact body bytes, or null when reading failed.</param>
/// <param name="FailureStatusCode">Status to answer with when <paramref name="Content"/> is null.</param>
internal readonly record struct BodyReadResult(ReadOnlyMemory<byte>? Content, int FailureStatusCode)
{
    public static BodyReadResult Complete(ReadOnlyMemory<byte> content) => new(content, 0);

    public static BodyReadResult Failed(int statusCode) => new(null, statusCode);
}

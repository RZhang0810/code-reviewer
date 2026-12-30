namespace CodeReviewer.Checkout;

/// <summary>Checks full commit IDs. GitLab projects use either SHA-1 (40 digits) or SHA-256 (64 digits).</summary>
internal static class CommitId
{
    public const int Sha1Length = 40;
    public const int Sha256Length = 64;

    public static bool IsValid(string? value) =>
        value is { Length: Sha1Length or Sha256Length } && value.All(char.IsAsciiHexDigitLower);

    public static string Shorten(string commitId) => commitId.Length > 8 ? commitId[..8] : commitId;
}

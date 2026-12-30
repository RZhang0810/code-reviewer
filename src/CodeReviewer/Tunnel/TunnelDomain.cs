namespace CodeReviewer.Tunnel;

/// <summary>Checks the configured ngrok domain before it is written to a configuration file or shown as a URL.</summary>
internal static class TunnelDomain
{
    private const string HttpsPrefix = "https://";
    private const int MaxLength = 253;

    /// <summary>Accepts a host name, also when it was pasted as an HTTPS URL without a path.</summary>
    public static string Normalize(string? value)
    {
        string domain = value?.Trim() ?? string.Empty;
        if (domain.StartsWith(HttpsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            domain = domain[HttpsPrefix.Length..];
        }

        return domain.TrimEnd('/').ToLowerInvariant();
    }

    public static bool IsValid(string domain)
    {
        string[] labels = domain.Split('.');
        return domain.Length <= MaxLength && labels.Length >= 2 && labels.All(IsValidLabel);
    }

    private static bool IsValidLabel(string label) =>
        label.Length is > 0 and <= 63
            && label[0] != '-'
            && label[^1] != '-'
            && label.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');
}

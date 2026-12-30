using System.Buffers.Text;

namespace CodeReviewer.Cli;

/// <summary>Finds mistakes in entered tokens, such as a swapped or cut value. The messages never repeat the value.</summary>
internal static class TokenFormat
{
    private const string SigningTokenPrefix = "whsec_";
    private const int MinimumLength = 8;

    public static string? FindAccessTokenProblem(string value)
    {
        if (value.StartsWith(SigningTokenPrefix, StringComparison.Ordinal))
        {
            return "This is a webhook signing token. Enter the project access token.";
        }

        return IsPlainToken(value) ? null : "This is not a project access token. It has no spaces or special characters.";
    }

    public static string? FindWebhookTokenProblem(string value, WebhookAuthentication authentication)
    {
        if (authentication == WebhookAuthentication.LegacyToken)
        {
            return IsPlainToken(value) ? null : "The secret token must have at least 8 characters and no spaces.";
        }

        if (!value.StartsWith(SigningTokenPrefix, StringComparison.Ordinal))
        {
            return $"A GitLab signing token starts with {SigningTokenPrefix}.";
        }

        return Base64.IsValid(value.AsSpan(SigningTokenPrefix.Length), out int decodedLength) && decodedLength > 0
            ? null
            : $"The part after {SigningTokenPrefix} is not valid Base64. Copy the whole token.";
    }

    private static bool IsPlainToken(string value) =>
        value.Length >= MinimumLength && value.All(character => character is > ' ' and <= '~');
}

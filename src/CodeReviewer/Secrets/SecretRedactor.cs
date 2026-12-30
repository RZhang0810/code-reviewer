using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeReviewer.Secrets;

/// <summary>Replaces known secret values first and recognizable credential formats second.</summary>
internal sealed class SecretRedactor(KnownSecrets knownSecrets) : ISecretRedactor
{
    private const string Placeholder = "[REDACTED]";
    private const string KeepPrefix = "${keep}" + Placeholder;

    public string Redact(string text) => Redact(text, out _);

    public string Redact(string text, out bool timedOut)
    {
        timedOut = false;
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string result = knownSecrets.Replace(text, Placeholder);
        try
        {
            result = SecretPatterns.PrivateKeys().Replace(result, match => RedactLines(match.Value));
            result = SecretPatterns.Tokens().Replace(result, Placeholder);
            result = SecretPatterns.AuthorizationValues().Replace(result, KeepPrefix);
            result = SecretPatterns.TokenHeaders().Replace(result, KeepPrefix);
            result = SecretPatterns.QueryParameters().Replace(result, KeepPrefix);
            result = SecretPatterns.AwsSecretKeys().Replace(result, KeepPrefix);
            result = SecretPatterns.ConnectionStringPasswords().Replace(result, KeepPrefix);
            return SecretPatterns.UrlUserInfo().Replace(result, KeepPrefix);
        }
        catch (RegexMatchTimeoutException)
        {
            // Text that could not be checked must not pass through.
            timedOut = true;
            return RedactLines(text);
        }
    }

    public string Summarize(string? text, int maxLength = 300)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength);
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        // Color sequences can split a token, so they are removed before the search for secrets.
        string plain = Redact(SecretPatterns.TerminalSequences().Replace(text, string.Empty));
        return Shorten(plain, maxLength);
    }

    public void Register(string secretValue) => knownSecrets.Add(secretValue);

    /// <summary>
    /// Replaces the content of every line and keeps line breaks and leading diff, quote or indentation marks, so a patch
    /// stays readable.
    /// </summary>
    private static string RedactLines(string text)
    {
        string[] lines = text.Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index];
            string ending = line.EndsWith('\r') ? "\r" : string.Empty;
            string content = line[..^ending.Length];
            string value = content.TrimStart(' ', '\t', '+', '-', '>', '|');
            if (value.Length > 0)
            {
                lines[index] = content[..^value.Length] + Placeholder + ending;
            }
        }

        return string.Join('\n', lines);
    }

    private static string Shorten(string text, int maxLength)
    {
        StringBuilder result = new(Math.Min(text.Length, maxLength));
        bool pendingSpace = false;
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.IsControl(rune))
            {
                pendingSpace = result.Length > 0;
                continue;
            }

            if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format)
            {
                continue;
            }

            int needed = rune.Utf16SequenceLength + (pendingSpace ? 1 : 0);
            if (result.Length + needed > maxLength)
            {
                return AppendEllipsis(result, maxLength);
            }

            if (pendingSpace)
            {
                result.Append(' ');
                pendingSpace = false;
            }

            result.Append(rune);
        }

        return result.ToString();
    }

    private static string AppendEllipsis(StringBuilder result, int maxLength)
    {
        if (result.Length >= maxLength)
        {
            result.Length = maxLength - 1;
        }

        // Do not leave half of a surrogate pair at the end.
        if (result.Length > 0 && char.IsHighSurrogate(result[^1]))
        {
            result.Length--;
        }

        return result.Append('…').ToString();
    }
}

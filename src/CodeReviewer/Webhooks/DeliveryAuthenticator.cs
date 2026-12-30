using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CodeReviewer.Secrets;
using Microsoft.Extensions.Primitives;
using StandardWebhooks;

namespace CodeReviewer.Webhooks;

/// <summary>
/// Verifies a delivery with the credential of one project. The project's configured method is the only one tried: a
/// signed project never falls back to the shared token.
/// </summary>
internal sealed class DeliveryAuthenticator(
    ReviewerSettings settings,
    ISecretStore secrets,
    TimeProvider timeProvider,
    ILogger<DeliveryAuthenticator> logger)
{
    private const string SigningTokenPrefix = "whsec_";
    private const string SignatureVersionPrefix = "v1,";
    private const int MaxDeliveryKeyLength = 128;
    private const int MaxTimestampLength = 12;
    private const int MaxSignatureHeaderLength = 2048;
    private const int MaxTokenLength = 1024;

    // Throws on invalid bytes and keeps a byte order mark, so encoding the text again yields the received bytes.
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public DeliveryIdentity Authenticate(ProjectContext project, IHeaderDictionary headers, ReadOnlySpan<byte> body)
    {
        string? secret = secrets.TryRead(project.Settings.SigningTokenRef);
        if (string.IsNullOrEmpty(secret))
        {
            logger.LogError(
                "Webhook secret {Setting} of project {Project} is missing or cannot be decrypted by this account.",
                project.Settings.SigningTokenRef,
                project.Alias);
            return DeliveryIdentity.Rejected;
        }

        return project.Settings.Authentication switch
        {
            WebhookAuthentication.Signed => VerifySignature(project, secret, headers, body),
            WebhookAuthentication.LegacyToken => VerifySharedToken(secret, headers),
            _ => DeliveryIdentity.Rejected
        };
    }

    private DeliveryIdentity VerifySignature(
        ProjectContext project,
        string secret,
        IHeaderDictionary headers,
        ReadOnlySpan<byte> body)
    {
        if (!TryGetSingle(headers, "webhook-id", MaxDeliveryKeyLength, out string? id)
            || !IsDeliveryKey(id)
            || !TryGetSingle(headers, "webhook-timestamp", MaxTimestampLength, out string? timestampText)
            || !TryReadTimestamp(timestampText, out DateTimeOffset timestamp)
            || !TryGetSingle(headers, "webhook-signature", MaxSignatureHeaderLength, out string? signatures))
        {
            return DeliveryIdentity.Rejected;
        }

        if (!TryReadSigningKey(secret, out byte[]? key))
        {
            logger.LogError(
                "Webhook secret {Setting} of project {Project} is not a whsec_ signing token.",
                project.Settings.SigningTokenRef,
                project.Alias);
            return DeliveryIdentity.Rejected;
        }

        if (!TryDecode(body, out string? payload))
        {
            return DeliveryIdentity.Rejected;
        }

        string expected = new StandardWebhook(key).Sign(id, timestamp, payload);
        return MatchesAny(expected, signatures) ? DeliveryIdentity.Authentic(id) : DeliveryIdentity.Rejected;
    }

    /// <summary>
    /// Compares every listed signature in constant time. The package computes the signature, but its own Verify method
    /// is not used: it skips the last of several signatures and has a fixed tolerance based on the system clock.
    /// </summary>
    private static bool MatchesAny(string expected, string signatures)
    {
        byte[] expectedBytes = Encoding.UTF8.GetBytes(expected);
        bool matched = false;
        foreach (string signature in signatures.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (signature.StartsWith(SignatureVersionPrefix, StringComparison.Ordinal))
            {
                matched |= CryptographicOperations.FixedTimeEquals(expectedBytes, Encoding.UTF8.GetBytes(signature));
            }
        }

        return matched;
    }

    private static DeliveryIdentity VerifySharedToken(string secret, IHeaderDictionary headers)
    {
        if (!TryGetSingle(headers, "X-Gitlab-Token", MaxTokenLength, out string? token))
        {
            return DeliveryIdentity.Rejected;
        }

        // Hashing first gives both sides the same length, so the comparison does not reveal the secret's length.
        byte[] expected = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        byte[] received = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return CryptographicOperations.FixedTimeEquals(expected, received)
            ? DeliveryIdentity.Authentic(ReadLegacyDeliveryKey(headers))
            : DeliveryIdentity.Rejected;
    }

    private static string? ReadLegacyDeliveryKey(IHeaderDictionary headers)
    {
        // Older GitLab versions do not send Idempotency-Key. A malformed one is not replaced.
        string header = headers.ContainsKey("Idempotency-Key") ? "Idempotency-Key" : "X-Gitlab-Event-UUID";
        return TryGetSingle(headers, header, MaxDeliveryKeyLength, out string? key) && IsDeliveryKey(key) ? key : null;
    }

    private bool TryReadTimestamp(string text, out DateTimeOffset timestamp)
    {
        timestamp = default;
        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds)
            || seconds.ToString(CultureInfo.InvariantCulture) != text)
        {
            return false;
        }

        long difference = Math.Abs(timeProvider.GetUtcNow().ToUnixTimeSeconds() - seconds);
        if (difference > settings.Webhook.TimestampToleranceSeconds)
        {
            return false;
        }

        timestamp = DateTimeOffset.FromUnixTimeSeconds(seconds);
        return true;
    }

    private static bool TryReadSigningKey(string secret, [NotNullWhen(true)] out byte[]? key)
    {
        key = null;
        if (!secret.StartsWith(SigningTokenPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            key = Convert.FromBase64String(secret[SigningTokenPrefix.Length..]);
            return key.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool TryDecode(ReadOnlySpan<byte> body, [NotNullWhen(true)] out string? payload)
    {
        try
        {
            payload = StrictUtf8.GetString(body);
            return true;
        }
        catch (DecoderFallbackException)
        {
            payload = null;
            return false;
        }
    }

    private static bool TryGetSingle(
        IHeaderDictionary headers,
        string name,
        int maxLength,
        [NotNullWhen(true)] out string? value)
    {
        value = headers.TryGetValue(name, out StringValues values) && values.Count == 1 ? values[0] : null;
        return value is not null && value.Length > 0 && value.Length <= maxLength;
    }

    /// <summary>
    /// Accepts the characters of GitLab's UUIDs and similar IDs. A full stop is refused because it separates the signed
    /// parts, so an ID that contains one could shift the boundary between ID, timestamp and body.
    /// </summary>
    private static bool IsDeliveryKey(string value) =>
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
}

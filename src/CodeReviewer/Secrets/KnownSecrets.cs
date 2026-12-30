using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Web;

namespace CodeReviewer.Secrets;

/// <summary>
/// The secret values this process has seen, with the encodings in which they can appear in output. It has no
/// dependencies, so the secret store, the redactor and the process runner can share it.
/// </summary>
internal sealed class KnownSecrets
{
    /// <summary>Shorter values are not stored as secrets, because replacing them would damage unrelated text.</summary>
    public const int MinimumLength = 8;

    private const string SigningTokenPrefix = "whsec_";
    private const string GitUserPrefix = "oauth2:";

    private readonly Lock _gate = new();
    private readonly HashSet<string> _forms = new(StringComparer.Ordinal);
    private volatile Snapshot _snapshot = new([], null);

    public void Add(string value)
    {
        // Lines are registered one by one, so replacing them never changes the line count of a text.
        string[] secrets = value
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(WithoutPrefix)
            .Where(secret => secret.Length >= MinimumLength)
            .ToArray();
        lock (_gate)
        {
            int previous = _forms.Count;
            foreach (string form in secrets.SelectMany(CreateForms).Where(form => form.Length >= MinimumLength))
            {
                _forms.Add(form);
            }

            if (_forms.Count != previous)
            {
                string[] ordered = [.. _forms.OrderByDescending(form => form.Length)];
                _snapshot = new Snapshot(ordered, SearchValues.Create(ordered, StringComparison.Ordinal));
            }
        }
    }

    /// <summary>Whether the whole text is a known secret or one of its encodings.</summary>
    public bool Contains(string text)
    {
        lock (_gate)
        {
            return _forms.Contains(text);
        }
    }

    public string Replace(string text, string placeholder)
    {
        Snapshot snapshot = _snapshot;
        if (snapshot.Search is null || !text.AsSpan().ContainsAny(snapshot.Search))
        {
            return text;
        }

        // Longer forms come first, so a short form never leaves the rest of a longer one behind.
        foreach (string form in snapshot.Forms)
        {
            text = text.Replace(form, placeholder, StringComparison.Ordinal);
        }

        return text;
    }

    private static IEnumerable<string> WithoutPrefix(string secret) =>
        secret.StartsWith(SigningTokenPrefix, StringComparison.Ordinal)
            ? [secret, secret[SigningTokenPrefix.Length..]]
            : [secret];

    private static IEnumerable<string> CreateForms(string secret)
    {
        List<string> forms =
        [
            secret,
            Uri.EscapeDataString(secret),
            HttpUtility.UrlEncode(secret),
            JsonEncodedText.Encode(secret).ToString()
        ];
        string[] encoded =
        [
            ToBase64(secret),
            ToBase64(GitUserPrefix + secret),
            .. Enumerable.Range(0, 3).Select(offset => ToEmbeddedBase64(secret, offset))
        ];
        forms.AddRange(encoded);
        forms.AddRange(encoded.Select(form => form.Replace('+', '-').Replace('/', '_')));
        return forms;
    }

    private static string ToBase64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=');

    /// <summary>
    /// The part of the Base64 text that stays the same when other bytes surround the secret, for example another user
    /// name in a Basic credential. It depends only on the position of the secret within a group of three bytes.
    /// </summary>
    private static string ToEmbeddedBase64(string secret, int offset)
    {
        byte[] secretBytes = Encoding.UTF8.GetBytes(secret);
        byte[] bytes = new byte[offset + secretBytes.Length];
        secretBytes.CopyTo(bytes, offset);

        // One leading byte affects two characters and two bytes affect three. An incomplete group affects its last one.
        int start = offset == 0 ? 0 : offset + 1;
        int completeCharacters = bytes.Length * 8 / 6;
        return Convert.ToBase64String(bytes)[start..completeCharacters];
    }

    private sealed record Snapshot(string[] Forms, SearchValues<string>? Search);
}

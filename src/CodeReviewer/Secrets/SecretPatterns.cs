using System.Text.RegularExpressions;

namespace CodeReviewer.Secrets;

/// <summary>
/// Recognizable credential formats. The group <c>keep</c> holds text in front of a value that stays readable. Except
/// for private key blocks no pattern matches a line break. Repetition is bounded or unambiguous, and the timeout is
/// only a last resort.
/// </summary>
internal static partial class SecretPatterns
{
    private const int TimeoutMilliseconds = 15_000;
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;

    private const string GitLabToken =
        @"gl(pat|dt|rtr?|cbt|ptt|oas|soat|imt|agent|ft|ffct|wt)-[A-Za-z0-9_-]{16,}(\.[A-Za-z0-9_-]+)*";

    private const string SigningToken = @"whsec_[A-Za-z0-9+/_-]{16,}={0,2}";

    // Scan each run once. An escaped newline or a URL escape can sit directly before the first eyJ.
    private const string JsonWebToken = @"(?<![A-Za-z0-9_-])[A-Za-z0-9_-]{11,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}";
    private const string GitHubToken = @"(gh[pousr]_|github_pat_)[A-Za-z0-9_]{36,}";

    // Require a digit to exclude ordinary names. Redact longer runs conservatively if the digit could be past the bound.
    private const string ModelProviderKey =
        @"sk-((ant|proj|svcacct|admin|None)-(?=[A-Za-z_-]{0,200}[0-9]|[A-Za-z_-]{201})[A-Za-z0-9_-]{20,}|[A-Za-z0-9]{32,})";

    private const string GoogleKey = @"AIza[A-Za-z0-9_-]{35}|ya29\.[A-Za-z0-9_-]{20,}|GOCSPX-[A-Za-z0-9_-]{20,}";
    private const string SlackToken = @"xox[abeoprs]-[A-Za-z0-9-]{10,}|xapp-[0-9]-[A-Za-z0-9-]{10,}";
    private const string AwsKeyId = @"(AKIA|ASIA|ABIA|ACCA)[A-Z0-9]{16}(?![A-Za-z0-9])";

    private const string KeyMarker = @"[A-Z0-9 ]{0,40}PRIVATE KEY( BLOCK)?-----";

    // An added patch line starts with '+', also a key character. Escaped line breaks separate key lines in JSON.
    private const string KeySeparator = @"(\n\+|\\[nr]|[^A-Za-z0-9+/=])";
    private const string KeyCharacter = @"[A-Za-z0-9+/=]";
    private const string KeyHeaderName = KeySeparator + @"{0,24}(Proc-Type|DEK-Info|Version|Comment|Hash|Charset)[ \t]*:";
    private const string KeyHeaderValue = @"([^\r\n\\]|\\(?![nr])){0,200}";

    // Repeated headers must not backtrack into one another. Only the last can share a line with the key material.
    private const string KeyHeaders =
        "(" + KeyHeaderName + "(?>" + KeyHeaderValue + ")){0,5}"
        + "(" + KeyHeaderName + KeyHeaderValue + ")?";

    // Don't retry blank added lines as one-character key fragments when the end marker is missing.
    private const string ShortKeyLine = "(?>" + KeySeparator + "{1,24})" + KeyCharacter + "{1,19}";

    /// <summary>Tokens with a distinctive prefix. The whole match is the secret.</summary>
    [GeneratedRegex(
        GitLabToken + "|" + SigningToken + "|" + JsonWebToken + @"|(?<![A-Za-z0-9])("
        + GitHubToken + "|" + ModelProviderKey + "|" + GoogleKey + "|" + SlackToken + "|" + AwsKeyId + ")",
        Options,
        TimeoutMilliseconds)]
    public static partial Regex Tokens();

    /// <summary>
    /// A private key with its content. The end marker is optional, because output can be cut. Code that only mentions the
    /// markers does not match, since at least one long run of key characters must follow.
    /// </summary>
    [GeneratedRegex(
        "-----BEGIN " + KeyMarker
        + KeyHeaders
        + "(?>" + KeySeparator + "{0,24}" + KeyCharacter + "{20,})+"
        + "((" + ShortKeyLine + "){0,3}" + KeySeparator + "{0,24}-----END " + KeyMarker + ")?",
        Options,
        TimeoutMilliseconds)]
    public static partial Regex PrivateKeys();

    /// <summary>Authorization headers, and Bearer or Basic values that look like a credential rather than prose.</summary>
    [GeneratedRegex(
        @"(?<keep>\bAuthorization\\?[""']?[ \t]{0,8}[:=,][ \t]{0,8}\\?[""']?(Bearer|Basic|Token|Digest)[ \t]{1,8})[A-Za-z0-9._~+/=-]{8,}"
        + @"|(?<keep>\b(Bearer|Basic)[ \t]{1,8})(?=[A-Za-z0-9._~+/-]*[0-9=])[A-Za-z0-9._~+/-]{16,}={0,2}",
        Options | RegexOptions.IgnoreCase,
        TimeoutMilliseconds)]
    public static partial Regex AuthorizationValues();

    /// <summary>GitLab token headers with a literal value, as in an HTTP dump, a curl argument or a string literal.</summary>
    [GeneratedRegex(
        @"(?<keep>\b((PRIVATE|JOB|DEPLOY)-TOKEN|X-Gitlab-Token)([ \t]{0,8}[:=][ \t]{0,8}\\?[""']?|\\?[""'][ \t]{0,8}[:=,][ \t]{0,8}\\?[""']))"
        + @"(?![$<{\[])[^\s""'\\(){}<>,;]{8,}",
        Options | RegexOptions.IgnoreCase,
        TimeoutMilliseconds)]
    public static partial Regex TokenHeaders();

    [GeneratedRegex(
        @"(?<keep>[?&](private_token|access_token|refresh_token|job_token|token|api_?key|client_secret|secret|password|sig|signature)=)"
        + @"(?![$<{\[])[^\s&""'\\#<>(){},;]{8,}",
        Options | RegexOptions.IgnoreCase,
        TimeoutMilliseconds)]
    public static partial Regex QueryParameters();

    [GeneratedRegex(
        @"(?<keep>aws_?secret_?(access_?)?key\\?[""']?[ \t]{0,8}[:=][ \t]{0,8}\\?[""']?)[A-Za-z0-9/+]{40}(?![A-Za-z0-9/+])",
        Options | RegexOptions.IgnoreCase,
        TimeoutMilliseconds)]
    public static partial Regex AwsSecretKeys();

    /// <summary>
    /// A password key directly after a separator or an opening quote, with a value that ends like one. An ordinary
    /// assignment starts a line and does not match.
    /// </summary>
    [GeneratedRegex(
        @"(?<=[;""'][ \t]{0,8})(?<keep>(password|pwd|accountkey|sharedaccesskey)[ \t]{0,4}=[ \t]{0,4})"
        + @"(?![<{*\[]|\$[{(])[^\s;""'<>]+(?=[ \t]{0,8}([;""'<\r\n]|\z))",
        Options | RegexOptions.IgnoreCase,
        TimeoutMilliseconds)]
    public static partial Regex ConnectionStringPasswords();

    /// <summary>User and password in a URL, or a long user part, which is usually a token.</summary>
    [GeneratedRegex(
        @"(?<keep>\b[a-z][a-z0-9+.-]{1,20}://)"
        + @"([^\s/:@""'<>{}?#]{0,256}:[^\s/@""'<>{}?#]{1,512}|[^\s/:@""'<>{}?#]{20,512})(?=@)",
        Options | RegexOptions.IgnoreCase,
        TimeoutMilliseconds)]
    public static partial Regex UrlUserInfo();

    /// <summary>Terminal color and cursor sequences.</summary>
    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]", Options, TimeoutMilliseconds)]
    public static partial Regex TerminalSequences();
}

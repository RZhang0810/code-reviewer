using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;
using CodeReviewer.Secrets;

namespace CodeReviewer.Tunnel;

/// <summary>Recognizes documented ngrok error codes that a quick restart cannot fix.</summary>
internal static partial class NgrokErrors
{
    // The endpoint is online, or the account's agent sessions are used up by another agent.
    private static readonly FrozenSet<int> RunningElsewhere = FrozenSet.ToFrozenSet([108, 129, 334, 348]);

    // Malformed, outdated, revoked, missing or insufficient credentials.
    private static readonly FrozenSet<int> Authtoken = FrozenSet.ToFrozenSet([105, 106, 107, 300, 4018]);

    // The domain is malformed, reserved by somebody else or not allowed for this account or authtoken.
    private static readonly FrozenSet<int> Domain = FrozenSet.ToFrozenSet(
        [313, 314, 316, 317, 318, 319, 320, 321, 322, 326, 327, 328, 329, 330, 331, 347, 354, 355, 396, 397]);

    // The account is suspended, unpaid, unverified or IP-restricted, or the agent is too old.
    private static readonly FrozenSet<int> Account = FrozenSet.ToFrozenSet([102, 103, 115, 116, 121, 123, 337, 338]);

    /// <summary>Returns null when the error has no known code or may go away by itself.</summary>
    public static NgrokFailure? Classify(string error, ISecretRedactor redactor)
    {
        Match match = ErrorCode().Match(error);
        if (!match.Success)
        {
            return null;
        }

        int code = int.Parse(match.Groups["code"].ValueSpan, CultureInfo.InvariantCulture);
        if (RunningElsewhere.Contains(code))
        {
            return new NgrokFailure(
                NgrokFailureKind.RunningElsewhere,
                $"Another ngrok agent already uses this domain or account ({match.Value}). Stop it to let this application take over.");
        }

        if (Authtoken.Contains(code))
        {
            return new NgrokFailure(
                NgrokFailureKind.Permanent,
                $"ngrok rejected the stored authtoken ({match.Value}). Store a valid one with 'tunnel configure' and restart.");
        }

        if (Domain.Contains(code))
        {
            return new NgrokFailure(
                NgrokFailureKind.Permanent,
                $"ngrok refused the domain in Tunnel.Domain: {redactor.Summarize(error)}");
        }

        return Account.Contains(code)
            ? new NgrokFailure(NgrokFailureKind.Permanent, $"ngrok refused the session: {redactor.Summarize(error)}")
            : null;
    }

    [GeneratedRegex(@"\bERR_NGROK_(?<code>[0-9]{1,6})\b", RegexOptions.CultureInvariant)]
    private static partial Regex ErrorCode();
}

using System.Security.Cryptography;
using System.Text;

namespace CodeReviewer.Review;

/// <summary>Builds the stable identity of an issue from properties that survive moved lines.</summary>
internal static class FindingIdentity
{
    /// <summary>Lowercase text with collapsed whitespace.</summary>
    public static string NormalizeRootCause(string rootCause) =>
        string.Join(' ', rootCause.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <param name="attempt">0 first. A higher value gives another ID when the shorter hash collides with a different issue.</param>
    public static string CreateId(MergeRequestKey mergeRequest, CandidateFinding candidate, int attempt)
    {
        string content = string.Join(
            '\n',
            mergeRequest.ToString(),
            NormalizeRootCause(candidate.RootCause),
            candidate.Location.NewPath,
            candidate.Symbol,
            attempt);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return $"CR-{Convert.ToHexString(hash, 0, 4)}";
    }

    /// <summary>True when both have the properties that <see cref="CreateId"/> uses.</summary>
    public static bool IsSame(Finding finding, CandidateFinding candidate) =>
        string.Equals(finding.NormalizedRootCause, NormalizeRootCause(candidate.RootCause), StringComparison.Ordinal)
        && string.Equals(finding.Location.NewPath, candidate.Location.NewPath, StringComparison.Ordinal)
        && string.Equals(finding.Symbol, candidate.Symbol, StringComparison.Ordinal);
}

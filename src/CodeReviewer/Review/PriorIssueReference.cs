using System.Text.RegularExpressions;

namespace CodeReviewer.Review;

/// <summary>
/// Keeps the earlier issue that a verdict refers to. A stored verdict has no field for it, so the reference is the first
/// sentence of the reason. It has to survive a restart between verification and publication.
/// </summary>
internal static partial class PriorIssueReference
{
    public static CandidateVerdict Attach(CandidateVerdict verdict, Finding issue) =>
        verdict with { Reason = $"Same issue as {issue.IssueId}. {verdict.Reason}" };

    public static string? Find(CandidateVerdict verdict)
    {
        Match match = Reference().Match(verdict.Reason);
        return match.Success ? match.Groups[1].Value : null;
    }

    public static string RemoveFrom(string reason) => Reference().Replace(reason, string.Empty, 1);

    [GeneratedRegex(@"^Same issue as (CR-[0-9A-F]{8})\. ", RegexOptions.CultureInvariant)]
    private static partial Regex Reference();
}

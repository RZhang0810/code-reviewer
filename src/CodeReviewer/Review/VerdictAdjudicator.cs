namespace CodeReviewer.Review;

/// <summary>
/// Settles the primary and the alternate decision. A problem that both confirm is published with the higher priority.
/// When they disagree on whether it is real, it is never published as a defect.
/// </summary>
internal sealed class VerdictAdjudicator(ProjectSettings project)
{
    /// <param name="selected">The candidate as it was sent for the second opinion.</param>
    /// <param name="primary">First decision. It is never a duplicate.</param>
    /// <param name="alternate">Independent decision with duplicates already resolved.</param>
    public CandidateVerdict Settle(CandidateFinding selected, CandidateVerdict primary, CandidateVerdict alternate)
    {
        FindingPriority priority = (FindingPriority)Math.Min((int)primary.Priority, (int)alternate.Priority);
        if (Agree(primary, alternate))
        {
            bool confirmed = primary.Disposition == FindingDisposition.Confirmed;
            return primary with
            {
                Priority = confirmed ? priority : primary.Priority,
                VerifiedFix = primary.VerifiedFix ?? alternate.VerifiedFix,
                FixAddressesCause = primary.FixAddressesCause && alternate.FixAddressesCause
            };
        }

        bool material = Blocks(selected, selected.Priority) || Blocks(selected, priority);
        return primary with
        {
            Disposition = FindingDisposition.Uncertain,
            Priority = priority,
            Reason = $"Two independent checks disagree. {Describe(primary)} {Describe(alternate)}",
            Disputed = material
        };
    }

    /// <summary>
    /// Rejected, pre-existing and out of scope all mean that there is nothing to publish for this change. A different
    /// priority alone is no disagreement.
    /// </summary>
    private static bool Agree(CandidateVerdict first, CandidateVerdict second) =>
        (first.Disposition == FindingDisposition.Confirmed) == (second.Disposition == FindingDisposition.Confirmed)
        && (first.Disposition == FindingDisposition.Uncertain) == (second.Disposition == FindingDisposition.Uncertain);

    private bool Blocks(CandidateFinding candidate, FindingPriority priority) =>
        BlockingPolicy.Blocks(project, priority, candidate.Category);

    private static string Describe(CandidateVerdict verdict)
    {
        const int limit = 700;
        string side = $"{verdict.Disposition} as {verdict.Priority}: {PriorIssueReference.RemoveFrom(verdict.Reason)}";
        if (side.Length <= limit)
        {
            return side;
        }

        int end = char.IsHighSurrogate(side[limit - 2]) ? limit - 2 : limit - 1;
        return side[..end] + "…";
    }
}

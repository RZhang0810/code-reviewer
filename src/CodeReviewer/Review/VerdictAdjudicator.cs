namespace CodeReviewer.Review;

/// <summary>Settles the primary and the alternate decision. Agreement stands. A material disagreement is never published.</summary>
internal sealed class VerdictAdjudicator(ProjectSettings project)
{
    /// <param name="selected">The candidate as it was sent for the second opinion.</param>
    /// <param name="primary">First decision. It is never a duplicate.</param>
    /// <param name="alternate">Independent decision with duplicates already resolved.</param>
    public CandidateVerdict Settle(CandidateFinding selected, CandidateVerdict primary, CandidateVerdict alternate)
    {
        if (Agree(selected, primary, alternate))
        {
            return primary with
            {
                VerifiedFix = primary.VerifiedFix ?? alternate.VerifiedFix,
                FixAddressesCause = primary.FixAddressesCause && alternate.FixAddressesCause
            };
        }

        FindingPriority priority = (FindingPriority)Math.Min((int)primary.Priority, (int)alternate.Priority);
        bool material = Blocks(selected, selected.Priority) || Blocks(selected, priority);
        return primary with
        {
            Disposition = FindingDisposition.Uncertain,
            Priority = priority,
            Reason = $"Two independent checks disagree. {Describe(primary)} {Describe(alternate)}",
            Disputed = material
        };
    }

    private bool Agree(CandidateFinding candidate, CandidateVerdict first, CandidateVerdict second)
    {
        bool firstConfirmed = first.Disposition == FindingDisposition.Confirmed;
        bool secondConfirmed = second.Disposition == FindingDisposition.Confirmed;
        if (firstConfirmed && secondConfirmed)
        {
            return Blocks(candidate, first.Priority) == Blocks(candidate, second.Priority);
        }

        // Rejected, pre-existing and out of scope all mean that there is nothing to publish for this change.
        return firstConfirmed == secondConfirmed
            && (first.Disposition == FindingDisposition.Uncertain) == (second.Disposition == FindingDisposition.Uncertain);
    }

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

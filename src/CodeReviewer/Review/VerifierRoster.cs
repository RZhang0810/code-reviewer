namespace CodeReviewer.Review;

/// <summary>The order in which configured verifiers act for one job.</summary>
/// <param name="verifiers">Configured verifiers in rotation order.</param>
/// <param name="assignedKey">The primary verifier saved for the job.</param>
internal sealed class VerifierRoster(IReadOnlyList<AgentAssignment> verifiers, string assignedKey)
{
    public string AssignedKey => assignedKey;

    /// <summary>The assigned verifier first, then the others as documented replacements.</summary>
    public IEnumerable<AgentAssignment> InOrder => StartingAfter(assignedKey, includeStart: true);

    /// <summary>True when another verifier had to act as the primary one.</summary>
    public bool IsReplacement(string primaryKey) => !string.Equals(primaryKey, assignedKey, StringComparison.Ordinal);

    /// <summary>
    /// The verifier for second opinions, or null when none is left. An assigned verifier that already failed in this job
    /// is not asked again.
    /// </summary>
    public AgentAssignment? FindAlternate(string primaryKey) =>
        StartingAfter(primaryKey, includeStart: false)
            .FirstOrDefault(verifier => !string.Equals(verifier.Agent, assignedKey, StringComparison.Ordinal)
                || !IsReplacement(primaryKey));

    private IEnumerable<AgentAssignment> StartingAfter(string key, bool includeStart)
    {
        int start = verifiers.ToList().FindIndex(verifier => string.Equals(verifier.Agent, key, StringComparison.Ordinal));
        int first = start < 0 ? 0 : start;
        IEnumerable<AgentAssignment> ordered = verifiers.Skip(first).Concat(verifiers.Take(first));
        return start >= 0 && !includeStart ? ordered.Skip(1) : ordered;
    }
}

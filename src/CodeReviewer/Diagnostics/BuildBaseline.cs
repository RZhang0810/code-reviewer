namespace CodeReviewer.Diagnostics;

/// <summary>The build of the base commit, used to tell new messages from old ones.</summary>
internal sealed record BuildBaseline(
    RepositoryFiles Files,
    IReadOnlyDictionary<string, int> Counts,
    BuildOutcome Outcome,
    bool Complete,
    string? Reason = null);

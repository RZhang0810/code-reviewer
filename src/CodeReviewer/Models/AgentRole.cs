namespace CodeReviewer.Models;

public enum AgentRole
{
    Dispatcher,
    Reviewer,
    Verifier,

    /// <summary>Checks a merge request before the merge, always in a new session and without code.</summary>
    FinalCheck
}

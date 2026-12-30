using CodeReviewer.Models;

namespace CodeReviewer.Dashboard;

/// <summary>One agent of a review, ready to show.</summary>
/// <param name="IsSecondOpinion">True for a verifier that judges only the critical cases again.</param>
internal sealed record AgentLine(
    string Name,
    string Effort,
    AgentActivityState State,
    string Status,
    TimeSpan? Elapsed,
    bool IsSecondOpinion = false);

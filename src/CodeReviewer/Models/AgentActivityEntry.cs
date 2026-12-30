namespace CodeReviewer.Models;

/// <summary>The latest turn of one agent and role. It holds no prompt, answer or session ID.</summary>
/// <param name="JobId">Null for a command or question outside a review.</param>
/// <param name="StartedAt">When the first turn for this work began to run. Null while it still waits.</param>
/// <param name="FinishedAt">Set after the turn ended.</param>
/// <param name="Problem">Sanitized reason of a failure.</param>
/// <param name="IsSecondOpinion">True while a verifier judges only the critical cases that another one already judged.</param>
internal sealed record AgentActivityEntry(
    long Sequence,
    Guid? JobId,
    MergeRequestKey MergeRequest,
    string AgentKey,
    string DisplayName,
    AgentRole Role,
    string Effort,
    AgentActivityState State,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    string? Problem,
    bool IsSecondOpinion = false);

namespace CodeReviewer.Persistence;

/// <summary>Usage and settings of one model turn. It holds no prompt or response text.</summary>
public sealed record AgentTurnRecord(
    Guid? JobId,
    MergeRequestKey MergeRequest,
    string AgentKey,
    string Role,
    string Status,
    AgentSettingsReport Requested,
    AgentSettingsReport? Effective,
    long? InputTokens,
    long? CachedInputTokens,
    long? OutputTokens,
    DateTimeOffset StartedAt,
    TimeSpan Duration,
    string? Problem);

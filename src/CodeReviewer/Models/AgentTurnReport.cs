namespace CodeReviewer.Models;

/// <summary>The result for the caller plus the usage that is only stored locally.</summary>
internal sealed record AgentTurnReport(AgentTurnResult Result)
{
    public long? InputTokens { get; init; }
    public long? CachedInputTokens { get; init; }
    public long? OutputTokens { get; init; }
}

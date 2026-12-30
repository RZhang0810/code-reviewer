namespace CodeReviewer.Domain;

/// <summary>What a review covers. <see cref="Focus"/> is untrusted requester text and is set only for focused reviews.</summary>
public sealed record ReviewScope(ReviewScopeKind Kind, string? Focus = null)
{
    public static ReviewScope Full { get; } = new(ReviewScopeKind.Full);
}

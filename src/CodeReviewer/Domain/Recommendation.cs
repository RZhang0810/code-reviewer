namespace CodeReviewer.Domain;

/// <summary>The advisory recommendation with every applicable reason, including lower-precedence ones.</summary>
public sealed record Recommendation(RecommendationKind Kind, IReadOnlyList<RecommendationReason> Reasons);

namespace CodeReviewer.Domain;

/// <summary>Merge recommendations in order of precedence.</summary>
public enum RecommendationKind
{
    Outdated,
    Blocked,
    Inconclusive,
    Pending,
    Ready
}

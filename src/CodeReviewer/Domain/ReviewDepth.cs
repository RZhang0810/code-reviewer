namespace CodeReviewer.Domain;

/// <summary>Ordered: a deeper review satisfies a request for a shallower one.</summary>
public enum ReviewDepth
{
    General = 0,
    InDepth = 1
}

namespace CodeReviewer.Domain;

/// <summary>P0 catastrophic, P1 significant, P2 meaningful but bounded, P3 minor and advisory.</summary>
public enum FindingPriority
{
    P0 = 0,
    P1 = 1,
    P2 = 2,
    P3 = 3
}

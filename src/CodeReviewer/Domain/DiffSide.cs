namespace CodeReviewer.Domain;

public enum DiffSide
{
    /// <summary>A line in the head version.</summary>
    New,

    /// <summary>A removed line that exists only in the base version.</summary>
    Old
}

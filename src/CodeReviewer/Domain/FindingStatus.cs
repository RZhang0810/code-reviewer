namespace CodeReviewer.Domain;

public enum FindingStatus
{
    Open,
    Fixed,

    /// <summary>A person resolved or rejected the issue on purpose. Do not raise it again without new evidence.</summary>
    Dismissed,
    Uncertain
}

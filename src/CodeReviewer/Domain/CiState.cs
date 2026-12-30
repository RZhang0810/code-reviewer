namespace CodeReviewer.Domain;

public enum CiState
{
    /// <summary>The project is explicitly configured without required CI and there is no pipeline.</summary>
    NotRequired,

    /// <summary>The pipeline is ambiguous, inaccessible or stale.</summary>
    Unknown,

    /// <summary>No pipeline exists for this revision.</summary>
    Missing,
    Pending,
    Passed,
    Failed
}

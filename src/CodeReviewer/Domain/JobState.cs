namespace CodeReviewer.Domain;

/// <summary>Lifecycle of a review job. The first three states hold the merge request's review slot.</summary>
public enum JobState
{
    /// <summary>The slot is held while admission rules run.</summary>
    Admitting,
    Queued,
    Running,

    /// <summary>All required coverage, verification and publication finished on the current revision.</summary>
    Completed,

    /// <summary>Results were published, but coverage, verification or publication was incomplete.</summary>
    Partial,
    Failed,
    Cancelled,
    Superseded,

    /// <summary>Admission rules decided that no review should run.</summary>
    Declined
}

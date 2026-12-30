namespace CodeReviewer.Persistence;

internal enum MergeState
{
    /// <summary>The final check found nothing against the merge.</summary>
    Checked,

    /// <summary>The final check found a reason to wait.</summary>
    Objected,

    /// <summary>No agent gave a usable answer.</summary>
    Unanswered,

    /// <summary>A person stopped the merge of this review.</summary>
    Cancelled,

    /// <summary>The request was about to be sent. Whether GitLab applied it has to be read from the merge request.</summary>
    Merging,
    Merged,

    /// <summary>GitLab clearly did not merge.</summary>
    Refused
}

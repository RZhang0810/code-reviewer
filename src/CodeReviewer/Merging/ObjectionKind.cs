namespace CodeReviewer.Merging;

/// <summary>Why the final check wants to wait. The summary shows a fixed text for each kind.</summary>
internal enum ObjectionKind
{
    None,
    WaitRequested,
    DependsOnOther,
    OpenQuestion,
    UnfinishedTask,
    Other
}

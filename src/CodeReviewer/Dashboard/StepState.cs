namespace CodeReviewer.Dashboard;

internal enum StepState
{
    Waiting,
    Working,
    Done,

    /// <summary>Ended, but something is missing.</summary>
    Attention,
    Failed
}

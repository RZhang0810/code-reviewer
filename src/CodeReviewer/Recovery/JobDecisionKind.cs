namespace CodeReviewer.Recovery;

internal enum JobDecisionKind
{
    /// <summary>End the job in a terminal state.</summary>
    Finish,

    /// <summary>End the job as superseded and queue one replacement for the latest revision.</summary>
    Replace,

    /// <summary>Return the job to the queue now.</summary>
    Requeue,

    /// <summary>Return the job to the queue after a delay.</summary>
    RetryLater,

    /// <summary>The lease was lost. Write nothing.</summary>
    Abandon
}

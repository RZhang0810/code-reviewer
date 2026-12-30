namespace CodeReviewer.Processes;

public interface IRunningProcess : IAsyncDisposable
{
    int ProcessId { get; }

    /// <summary>Completes with the exit code when the process ends.</summary>
    Task<int> Completion { get; }
}

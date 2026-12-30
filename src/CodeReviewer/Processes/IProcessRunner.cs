namespace CodeReviewer.Processes;

/// <summary>
/// Runs child processes in their own Windows job object, so a timeout, cancellation or host exit ends the whole tree
/// and nothing outside it. The base environment is a copy of the current one without this application's secrets.
/// </summary>
public interface IProcessRunner
{
    /// <summary>
    /// Runs to completion and drains both streams. A timeout is reported in the result. Cancellation ends the tree and
    /// throws <see cref="OperationCanceledException"/>. A missing executable throws <see cref="ToolUnavailableException"/>.
    /// </summary>
    Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken);

    /// <summary>Starts a long-running process, such as the tunnel. Disposing it ends its process tree.</summary>
    IRunningProcess Start(ProcessRequest request);
}

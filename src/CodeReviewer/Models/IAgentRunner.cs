namespace CodeReviewer.Models;

/// <summary>
/// Runs model turns through the local CLIs. It resumes the exact saved session for the merge request, agent, profile
/// and role, or creates one and saves its native ID as soon as the CLI reports it. Turns in one session run one at a
/// time, and the global process limit applies to all agents together.
/// </summary>
public interface IAgentRunner
{
    /// <summary>
    /// Runs one turn from the merge request's launch directory. Failures are reported in the result and recorded.
    /// Cancellation ends only this turn's processes and throws <see cref="OperationCanceledException"/>.
    /// </summary>
    Task<AgentTurnResult> RunAsync(AgentTurnRequest request, CancellationToken cancellationToken);
}

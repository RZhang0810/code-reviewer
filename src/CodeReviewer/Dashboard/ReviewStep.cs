namespace CodeReviewer.Dashboard;

/// <summary>One step of a running review.</summary>
/// <param name="Note">A short result or what the step is doing.</param>
/// <param name="Elapsed">Null while the step waits, and when this window did not see it start.</param>
/// <param name="Progress">Finished and total units of work. Null when nothing can be counted.</param>
/// <param name="Agents">Agents that worked on the step.</param>
internal sealed record ReviewStep(
    string Name,
    StepState State,
    string Note,
    TimeSpan? Elapsed,
    (int Done, int Total)? Progress,
    IReadOnlyList<AgentLine> Agents);

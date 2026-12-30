namespace CodeReviewer.Models;

/// <summary>What an agent is doing now, for the local console only.</summary>
internal enum AgentActivityState
{
    /// <summary>Waits for its conversation or a free process slot.</summary>
    Waiting,
    Working,
    Done,
    Failed
}

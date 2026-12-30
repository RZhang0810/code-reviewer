namespace CodeReviewer.Models;

/// <summary>Checks CLIs, sign-in state, model names and efforts for <c>doctor</c> without any model call.</summary>
public interface IAgentInspector
{
    Task<IReadOnlyList<AgentCheck>> InspectAsync(CancellationToken cancellationToken);

    /// <summary>Returns the copyable PowerShell commands that open a session, including the change of directory.</summary>
    string GetResumeCommand(Persistence.AgentSession session);
}

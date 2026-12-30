namespace CodeReviewer.Common;

/// <summary>Marks log entries that a console screen treats differently. The log itself keeps all of them.</summary>
internal static class LogEvents
{
    /// <summary>A failed agent turn. The live overview already reports the agent's result in its own words.</summary>
    public static readonly EventId AgentTurnFailed = new(1, nameof(AgentTurnFailed));
}

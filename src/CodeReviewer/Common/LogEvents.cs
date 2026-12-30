namespace CodeReviewer.Common;

/// <summary>Marks log entries that a console screen treats differently. The log itself keeps all of them.</summary>
internal static class LogEvents
{
    /// <summary>A failed agent turn. The live overview already reports the agent's result in its own words.</summary>
    public static readonly EventId AgentTurnFailed = new(1, nameof(AgentTurnFailed));

    /// <summary>The bot merged. The live overview shows it although it is no problem.</summary>
    public static readonly EventId Merged = new(2, nameof(Merged));

    /// <summary>The state of an automatic merge changed, for example because it waits. The live overview shows it.</summary>
    public static readonly EventId MergeStatus = new(3, nameof(MergeStatus));
}

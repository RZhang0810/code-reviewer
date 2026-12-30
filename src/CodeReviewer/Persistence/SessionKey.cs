using CodeReviewer.Models;

namespace CodeReviewer.Persistence;

/// <summary>Identity of an active session. <see cref="ProfileDirectory"/> is the expanded absolute profile root.</summary>
public sealed record SessionKey(
    MergeRequestKey MergeRequest,
    string AgentKey,
    string ProfileDirectory,
    AgentRole Role)
{
    /// <summary>Set only on the turn's copy, never on the key used to serialize turns.</summary>
    internal long? ResetSequence { get; init; }
}

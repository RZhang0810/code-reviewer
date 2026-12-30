using CodeReviewer.Models;

namespace CodeReviewer.Persistence;

/// <summary>A native CLI conversation used for one agent and role on one merge request.</summary>
public sealed record AgentSession(
    long Id,
    SessionKey Key,
    AgentCli Cli,
    string NativeSessionId,
    string WorkingDirectory,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RetiredAt,
    long? RetiredByNoteId)
{
    public bool IsActive => RetiredAt is null;
}

namespace CodeReviewer.Models;

/// <summary>
/// Why a turn failed. The problem is written by this application and never quotes the CLI, because the text can reach a
/// GitLab summary and CLI output can contain session IDs, local paths or merge request content.
/// </summary>
internal sealed record AgentFailure(AgentTurnStatus Status, string Problem);

namespace CodeReviewer.Models;

/// <summary>Readiness of one CLI and profile, shared by all agents that use them.</summary>
/// <param name="Models">Listed models, or null when the CLI cannot list them.</param>
internal sealed record AgentCliState(bool Ready, string Detail, IReadOnlyList<AgentModelInfo>? Models = null);

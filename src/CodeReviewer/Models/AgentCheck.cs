namespace CodeReviewer.Models;

/// <summary>Local readiness of one agent, found without running a model.</summary>
public sealed record AgentCheck(string AgentKey, bool Ready, string Detail);

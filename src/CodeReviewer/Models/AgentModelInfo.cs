namespace CodeReviewer.Models;

/// <summary>A model listed by a CLI. Null values mean that the CLI does not list them.</summary>
internal sealed record AgentModelInfo(string Id, IReadOnlyList<string>? Efforts, long? MaxContextWindow);

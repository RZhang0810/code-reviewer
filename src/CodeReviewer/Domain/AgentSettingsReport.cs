namespace CodeReviewer.Domain;

/// <summary>Requested or effective agent settings. A null value means the CLI did not confirm it.</summary>
public sealed record AgentSettingsReport(
    string? Model,
    string? Effort,
    long? ContextWindow,
    string? AccessMode);

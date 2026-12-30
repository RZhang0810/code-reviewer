namespace CodeReviewer.Processes;

/// <summary>A configured local tool is missing or cannot start.</summary>
public sealed class ToolUnavailableException(string tool, string message) : Exception(message)
{
    public string Tool { get; } = tool;
}

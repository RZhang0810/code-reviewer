namespace CodeReviewer.Processes;

/// <summary>Finds trusted local tools: git, agy, claude, codex, ngrok, docker and pwsh.</summary>
public interface IToolLocator
{
    /// <summary>
    /// Uses the configured path first, then the known local install and PATH. Never searches the working directory.
    /// An npm command shim is resolved to node.exe plus its script, so no shell is involved.
    /// Throws <see cref="ToolUnavailableException"/> when nothing usable exists.
    /// </summary>
    ResolvedTool Locate(string tool);
}

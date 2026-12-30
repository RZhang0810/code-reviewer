namespace CodeReviewer.Cli;

public interface IConsolePrompt
{
    /// <summary>Reads a line, or returns the default when the answer is empty.</summary>
    string ReadLine(string prompt, string? defaultValue = null);

    /// <summary>Reads a value without echoing it. Returns null when nothing was entered. Fails when input is redirected.</summary>
    string? ReadSecret(string prompt);

    bool Confirm(string prompt, bool defaultValue);
}

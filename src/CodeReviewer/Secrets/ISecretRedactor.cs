namespace CodeReviewer.Secrets;

/// <summary>Removes credentials from text before it is logged, stored, sent to a model or published.</summary>
public interface ISecretRedactor
{
    /// <summary>
    /// Replaces known secret values and recognizable token formats with a fixed placeholder. Line count is preserved,
    /// so line numbers in evidence stay correct.
    /// </summary>
    string Redact(string text);

    /// <summary>Also reports when a timeout forced all lines to be redacted instead of just the credentials.</summary>
    string Redact(string text, out bool timedOut);

    /// <summary>Redacts, collapses to one line and shortens a message for logs or status text.</summary>
    string Summarize(string? text, int maxLength = 300);

    /// <summary>Adds a value to remove from now on, for example a token that was just read.</summary>
    void Register(string secretValue);
}

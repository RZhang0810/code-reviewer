using CodeReviewer.Checkout;
using CodeReviewer.Secrets;

namespace CodeReviewer.Review;

/// <summary>
/// Cleans text written by a model before it is stored or published. Models run with full access, so their text can
/// contain secrets and local paths even though the prompts forbid it.
/// </summary>
internal sealed class ModelTextCleaner
{
    private readonly ISecretRedactor _redactor;
    private readonly List<(string Text, string Replacement)> _localPaths = [];

    public ModelTextCleaner(ISecretRedactor redactor, CheckoutLayout layout)
    {
        _redactor = redactor;
        AddLocalPath(layout.SourceDirectory + Path.DirectorySeparatorChar, string.Empty);
        AddLocalPath(layout.SourceDirectory, "the source checkout");
        AddLocalPath(layout.EvidenceDirectory, "the evidence");
        AddLocalPath(layout.LaunchDirectory, "the review directory");
        AddLocalPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "the local profile");
    }

    public string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string cleaned = _redactor.Redact(text).ReplaceLineEndings("\n");
        foreach ((string path, string replacement) in _localPaths)
        {
            cleaned = cleaned.Replace(path, replacement, StringComparison.OrdinalIgnoreCase);
        }

        return cleaned.Trim();
    }

    public string? CleanOptional(string? text)
    {
        string cleaned = Clean(text);
        return cleaned.Length == 0 ? null : cleaned;
    }

    /// <summary>One short line for a reason or limitation.</summary>
    public string Summarize(string? text, int maxLength = 300) => _redactor.Summarize(Clean(text), maxLength);

    private void AddLocalPath(string path, string replacement)
    {
        if (path.Length == 0)
        {
            return;
        }

        string forward = path.Replace('\\', '/');
        _localPaths.Add((path, replacement));
        _localPaths.Add((path.Replace(@"\", @"\\", StringComparison.Ordinal), replacement));
        _localPaths.Add((forward, replacement));

        // Git Bash writes C:/work as /c/work.
        if (forward.Length > 2 && forward[1] == ':')
        {
            _localPaths.Add(($"/{forward[0]}{forward[2..]}", replacement));
        }
    }
}

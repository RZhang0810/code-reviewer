using System.Security.Cryptography;
using System.Text.RegularExpressions;
using CodeReviewer.Review;
using CodeReviewer.Secrets;

namespace CodeReviewer.Commands;

/// <summary>
/// Fills an embedded prompt. Untrusted text goes into blocks marked with a random boundary that is new for every
/// prompt, so the text cannot close its own block. The template is filled in one pass, so inserted text is never
/// treated as a placeholder.
/// </summary>
internal sealed partial class CommandPrompt
{
    private const string None = "(none)";

    private readonly ISecretRedactor _redactor;
    private readonly string _boundary = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public CommandPrompt(ISecretRedactor redactor)
    {
        _redactor = redactor;
        _values["boundary"] = _boundary;
    }

    /// <summary>Adds a value that the application created itself.</summary>
    public CommandPrompt AddFact(string name, string value)
    {
        _values[name] = value;
        return this;
    }

    /// <summary>Adds untrusted text as a delimited block, redacted and shortened when needed.</summary>
    public CommandPrompt AddData(string name, string? text, int maxLength)
    {
        string content = string.IsNullOrWhiteSpace(text) ? None : _redactor.Redact(text.ReplaceLineEndings("\n"));
        string remark = string.Empty;
        if (content.Length > maxLength)
        {
            content = content[..maxLength];
            remark = "\n(The application shortened this block.)";
        }

        _values[name] = $"<<<DATA {name} {_boundary}>>>\n{content}\n<<<END {name} {_boundary}>>>{remark}";
        return this;
    }

    public string Render(string promptName) =>
        Placeholder().Replace(
            PromptLibrary.Read(promptName),
            match => _values.TryGetValue(match.Groups["name"].Value, out string? value)
                ? value
                : throw new InvalidOperationException($"Prompt '{promptName}' has no value for {match.Value}."));

    [GeneratedRegex(@"\{\{(?<name>[a-zA-Z]+)\}\}")]
    private static partial Regex Placeholder();
}

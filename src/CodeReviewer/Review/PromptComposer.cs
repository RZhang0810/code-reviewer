using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace CodeReviewer.Review;

/// <summary>
/// Builds one prompt from embedded templates. Untrusted values go into data blocks whose boundary is random for each
/// prompt, so their content cannot close a block.
/// </summary>
internal sealed partial class PromptComposer
{
    private readonly List<string> _blocks = [];

    public string Boundary { get; } = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>All data blocks added so far, in order.</summary>
    public string Data => _blocks.Count == 0 ? "There is no additional data." : string.Join("\n\n", _blocks);

    public PromptComposer AddData(string name, string content)
    {
        _blocks.Add($"<<<DATA {name} {Boundary}>>>\n{content}\n<<<END {name} {Boundary}>>>");
        return this;
    }

    /// <summary>Fills a template in one pass, so a placeholder inside a value is never expanded.</summary>
    public string Render(string template, IReadOnlyDictionary<string, string> values)
    {
        string text = PromptLibrary.Read(template).ReplaceLineEndings("\n");
        return Placeholder().Replace(text, match => GetValue(template, match.Groups[1].Value, values));
    }

    private string GetValue(string template, string name, IReadOnlyDictionary<string, string> values)
    {
        if (values.TryGetValue(name, out string? value))
        {
            return value;
        }

        return name switch
        {
            "boundary" => Boundary,
            "data" => Data,
            _ => throw new InvalidOperationException($"Prompt '{template}' has no value for '{name}'.")
        };
    }

    [GeneratedRegex(@"\{\{([A-Za-z]+)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}

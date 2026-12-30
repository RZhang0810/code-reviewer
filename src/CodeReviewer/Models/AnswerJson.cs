using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace CodeReviewer.Models;

/// <summary>Reads the JSON object of a final answer. Only surrounding whitespace and one Markdown fence are allowed.</summary>
internal static class AnswerJson
{
    private const string Fence = "```";

    public static bool TryExtract(string? answer, [NotNullWhen(true)] out string? json)
    {
        json = null;
        if (string.IsNullOrWhiteSpace(answer) || RemoveFence(answer.Trim()) is not { } content)
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(content);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            json = document.RootElement.GetRawText();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Returns the text inside the fence, the text itself when it has none, or null for a broken fence.</summary>
    private static string? RemoveFence(string text)
    {
        if (!text.StartsWith(Fence, StringComparison.Ordinal))
        {
            return text;
        }

        int firstLineEnd = text.IndexOf('\n', StringComparison.Ordinal);
        if (firstLineEnd < 0 || !text.EndsWith(Fence, StringComparison.Ordinal) || text.Length < firstLineEnd + Fence.Length)
        {
            return null;
        }

        string language = text[Fence.Length..firstLineEnd].Trim();
        bool isJson = language.Length == 0 || language.Equals("json", StringComparison.OrdinalIgnoreCase);
        return isJson ? text[(firstLineEnd + 1)..^Fence.Length] : null;
    }
}

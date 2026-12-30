using System.Text.Json;

namespace CodeReviewer.Commands;

/// <summary>A model's answer to a question. Untrusted model output.</summary>
internal sealed record ModelAnswer(string? Answer, bool? NeedsSource, IReadOnlyList<AnswerReference?>? References)
{
    /// <summary>Reads an answer from saved evidence. An answer without text is valid only when source is needed.</summary>
    public static ModelAnswer? ReadFromEvidence(string json)
    {
        ModelAnswer? answer = Deserialize(json);
        return answer is { NeedsSource: true } || HasText(answer) ? answer : null;
    }

    /// <summary>Reads an answer that a reviewer gave after inspecting the source. It must have text.</summary>
    public static ModelAnswer? ReadFromSource(string json)
    {
        ModelAnswer? answer = Deserialize(json);
        return HasText(answer) ? answer : null;
    }

    private static ModelAnswer? Deserialize(string json)
    {
        ModelAnswer? answer = JsonSerializer.Deserialize<ModelAnswer>(json, JsonDefaults.Compact);
        return answer is { NeedsSource: not null, References: not null } && !answer.References.Contains(null)
            ? answer
            : null;
    }

    private static bool HasText(ModelAnswer? answer) => !string.IsNullOrWhiteSpace(answer?.Answer);
}

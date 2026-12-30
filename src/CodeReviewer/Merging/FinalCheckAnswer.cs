using System.Text.Json;

namespace CodeReviewer.Merging;

/// <summary>The answer of the final check. It can only stop a merge.</summary>
internal sealed record FinalCheckAnswer(bool? Clear, ObjectionKind? Objection, long? NoteId, string? Reason)
{
    /// <summary>Returns null when the answer breaks the contract or contradicts itself.</summary>
    public static FinalCheckAnswer? Read(string json)
    {
        FinalCheckAnswer? answer = JsonSerializer.Deserialize<FinalCheckAnswer>(json, JsonDefaults.Compact);
        return answer is { Clear: bool clear, Objection: ObjectionKind kind }
            && Enum.IsDefined(kind)
            && clear == (kind == ObjectionKind.None)
            ? answer
            : null;
    }

    /// <summary>Fixed words, because the model has read untrusted comments and some may be internal.</summary>
    public static string Describe(ObjectionKind kind) => kind switch
    {
        ObjectionKind.WaitRequested => "someone asked to wait",
        ObjectionKind.DependsOnOther => "it depends on something else",
        ObjectionKind.OpenQuestion => "a question is still open",
        ObjectionKind.UnfinishedTask => "a task is not finished",
        _ => "the final check found a problem"
    };
}

using System.Text.Json;

namespace CodeReviewer.Commands;

/// <summary>
/// How a dispatcher model understood a request. The contract has no field for fresh sessions, authorization,
/// credentials, shell commands or GitLab operations, so a model cannot choose them.
/// </summary>
internal sealed record DispatcherAnswer(
    CommandIntent? Intent,
    ReviewDepth? Depth,
    ReviewScopeKind? Scope,
    string? Focus,
    string? Clarification)
{
    /// <summary>Returns null when a required field is missing or has a value outside the contract.</summary>
    public static DispatcherAnswer? Read(string json)
    {
        DispatcherAnswer? answer = JsonSerializer.Deserialize<DispatcherAnswer>(json, JsonDefaults.Compact);
        return answer is { Intent: CommandIntent intent, Depth: ReviewDepth depth, Scope: ReviewScopeKind scope }
            && Enum.IsDefined(intent)
            && Enum.IsDefined(depth)
            && Enum.IsDefined(scope)
            ? answer
            : null;
    }
}

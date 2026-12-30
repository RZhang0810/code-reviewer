using CodeReviewer.Publication;

namespace CodeReviewer.Commands;

/// <summary>Fixed wording of short command replies. Every untrusted value is escaped here.</summary>
internal static class ReplyText
{
    public const string Refusal =
        "I accept commands only from approved users of this project, so I did nothing with this comment.";

    public const string NotOpen = "This merge request is not open, so I did not start a review.";

    /// <summary>Formats a command as inline code, so it never notifies the bot's account.</summary>
    public static string Command(ProjectContext project, string arguments) =>
        GitLabMarkdown.InlineCode($"@{project.Bot.Username} {arguments}".TrimEnd());

    public static string Help(ProjectContext project) =>
        $"""
        Start a new comment with one of these commands:

        | Command | Action |
        |---|---|
        | {Command(project, "review")} | General review of the full merge request |
        | {Command(project, "in-depth")} | In-depth review of the full merge request |
        | {Command(project, "focus <area>")} | Review the named paths, component or behavior |
        | {Command(project, "incremental")} | Review the changes since the last complete review |
        | {Command(project, "recheck")} | Check my earlier findings against the current commit |
        | {Command(project, "fresh")} | Start new sessions and review again. Can be followed by any review command |
        | {Command(project, "<question>")} | Answer a question about this merge request |
        | {Command(project, "status")} | Show the progress or the last result |
        | {Command(project, "cancel")} | Stop the active review{(project.Settings.AutoMerge ? " or the automatic merge" : string.Empty)} |

        You can add {GitLabMarkdown.InlineCode("in-depth")} to a focused, incremental or recheck request.
        """;

    /// <summary>One short question plus the simple commands. The question is plain, untrusted text.</summary>
    public static string Clarification(ProjectContext project, string? question)
    {
        string text = string.IsNullOrWhiteSpace(question)
            ? "I am not sure what you want me to do."
            : GitLabMarkdown.EscapeLine(question);
        string[] examples = ["review", "in-depth", "focus <area>", "recheck"];
        string commands = string.Join(", ", examples.Select(example => Command(project, example)));
        return $"{text}\n\nYou can write {commands} or a question. {Command(project, "help")} shows every command.";
    }

    /// <summary>Describes a request inside a sentence, for example "in-depth review of the full merge request".</summary>
    public static string Describe(ReviewRequest request)
    {
        string depth = Describe(request.Depth);
        return request.Scope.Kind switch
        {
            ReviewScopeKind.Focused => $"{depth} review focused on {GitLabMarkdown.InlineCode(request.Scope.Focus, 200)}",
            ReviewScopeKind.Incremental => $"{depth} review of the changes since the last complete review",
            ReviewScopeKind.Recheck => $"{depth} recheck of earlier findings",
            _ => $"{depth} review of the full merge request"
        };
    }

    public static string Describe(ReviewDepth depth) => depth == ReviewDepth.InDepth ? "in-depth" : "general";
}

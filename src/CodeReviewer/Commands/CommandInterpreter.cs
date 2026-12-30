using CodeReviewer.Review;
using CodeReviewer.Secrets;

namespace CodeReviewer.Commands;

/// <summary>
/// Turns the text after the mention into a command. Documented forms are parsed in code. A model only helps with
/// natural language, and code checks its answer and makes every decision that has an effect.
/// </summary>
internal sealed class CommandInterpreter(DispatcherClient dispatchers, ISecretRedactor redactor)
{
    private const int MaxRequestLength = 20_000;
    private const string NotInterpreted =
        "I could not interpret this request right now. Please post it again later.";
    private const string CancelNeedsCommand =
        "Do you want to stop the active review? If so, write only the word cancel after the mention.";

    public async Task<ReviewCommand> InterpretAsync(
        MergeRequestKey mergeRequest,
        AddressedComment comment,
        CancellationToken cancellationToken)
    {
        if (CommandParser.Parse(comment) is ReviewCommand command)
        {
            return command;
        }

        string prompt = new CommandPrompt(redactor)
            .AddData("request", comment.FullText, MaxRequestLength)
            .Render("dispatcher.md");
        DispatcherAnswer? answer = await dispatchers.AskAsync(
            mergeRequest,
            prompt,
            PromptLibrary.Read("Schemas.dispatcher.json"),
            DispatcherAnswer.Read,
            cancellationToken);
        return answer is null ? CommandParser.Unclear(comment, NotInterpreted) : Convert(comment, answer);
    }

    private static ReviewCommand Convert(AddressedComment comment, DispatcherAnswer answer) => answer.Intent switch
    {
        CommandIntent.Review => ConvertReview(comment, answer),
        CommandIntent.Question => CommandParser.Simple(comment, CommandIntent.Question),
        CommandIntent.Status => CommandParser.Simple(comment, CommandIntent.Status),
        CommandIntent.Help => CommandParser.Simple(comment, CommandIntent.Help),

        // Stopping work needs an explicit command. A model's reading of a sentence is not enough.
        CommandIntent.Cancel => CommandParser.Unclear(comment, CancelNeedsCommand),
        _ => CommandParser.Unclear(comment, ToLine(answer.Clarification))
    };

    private static ReviewCommand ConvertReview(AddressedComment comment, DispatcherAnswer answer)
    {
        ReviewScopeKind kind = answer.Scope ?? ReviewScopeKind.Full;
        string? focus = null;
        if (kind == ReviewScopeKind.Focused)
        {
            focus = ToLine(answer.Focus);
            if (focus is null || focus.Length > ReviewPhraseParser.MaxFocusLength)
            {
                return CommandParser.Unclear(comment, ReviewPhraseParser.FocusMissing);
            }
        }

        // Fresh comes only from the word directly after the mention, never from the model.
        ReviewRequest request = new(
            answer.Depth ?? ReviewDepth.General,
            new ReviewScope(kind, focus),
            comment.Fresh);
        return CommandParser.Review(comment, request);
    }

    /// <summary>Joins a model's text into one line, or returns null when it is blank.</summary>
    private static string? ToLine(string? text)
    {
        string[] words = (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string line = string.Join(' ', words);
        return line.Length == 0 ? null : line;
    }
}

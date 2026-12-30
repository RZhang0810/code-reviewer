using System.Text.RegularExpressions;

namespace CodeReviewer.Commands;

/// <summary>Recognizes the documented command forms without a model.</summary>
internal static partial class CommandParser
{
    public const string FreshNeedsReview =
        "The word fresh starts new sessions together with a review. Add a review such as in-depth or focus and an area, "
        + "or leave out fresh.";

    /// <summary>Longer texts are not simple commands. The limit also bounds the work of the patterns below.</summary>
    private const int MaxCommandLength = 1000;

    private const string TextOutsideCode = "I found only quoted text or code after the mention. What should I do?";

    private static readonly HashSet<string> StatusWords = ["status", "progress"];
    private static readonly HashSet<string> HelpWords = ["help", "commands", "usage"];
    private static readonly HashSet<string> CancelWords = ["cancel", "stop", "abort"];

    /// <summary>Words that may stand next to a status, help or cancel word without changing its meaning.</summary>
    private static readonly HashSet<string> NeutralWords =
        ["the", "this", "current", "active", "running", "queued", "review", "job", "please", "show"];

    /// <summary>Returns null when the text needs a model to understand it.</summary>
    public static ReviewCommand? Parse(AddressedComment comment)
    {
        string text = Whitespace().Replace(comment.Instruction, " ").Trim();
        if (text.Length == 0)
        {
            return comment.FullText.Length == 0
                ? Review(comment, new ReviewRequest(ReviewDepth.General, ReviewScope.Full, comment.Fresh))
                : Unclear(comment, comment.Fresh ? FreshNeedsReview : TextOutsideCode);
        }

        if (!text.Any(char.IsLetterOrDigit))
        {
            return Unclear(comment, null);
        }

        if (text.Length > MaxCommandLength)
        {
            return null;
        }

        return FindSimpleIntent(text) is CommandIntent intent
            ? Simple(comment, intent)
            : ReviewPhraseParser.Parse(text, comment);
    }

    public static ReviewCommand Review(AddressedComment comment, ReviewRequest request) =>
        new(CommandIntent.Review, request, comment.FullText);

    public static ReviewCommand Unclear(AddressedComment comment, string? clarification) =>
        new(CommandIntent.Unclear, null, comment.FullText, clarification);

    /// <summary>A command other than a review. After fresh it is a contradiction, and a guess must not reset anything.</summary>
    public static ReviewCommand Simple(AddressedComment comment, CommandIntent intent) =>
        comment.Fresh
            ? Unclear(comment, FreshNeedsReview)
            : new ReviewCommand(intent, null, comment.FullText);

    private static CommandIntent? FindSimpleIntent(string text)
    {
        List<string> words = Word().Matches(text.ToLowerInvariant()).Select(match => match.Value).ToList();
        if (IsPhrase(words, StatusWords))
        {
            return CommandIntent.Status;
        }

        if (IsPhrase(words, HelpWords))
        {
            return CommandIntent.Help;
        }

        // "cancel?" may be a question about cancelling.
        return IsPhrase(words, CancelWords) && !text.Contains('?') ? CommandIntent.Cancel : null;
    }

    private static bool IsPhrase(List<string> words, HashSet<string> keywords) =>
        words.Any(keywords.Contains)
        && words.All(word => keywords.Contains(word) || NeutralWords.Contains(word));

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"[\p{L}\p{N}_'’/\\.-]*[\p{L}\p{N}_]")]
    private static partial Regex Word();
}

namespace CodeReviewer.Domain;

/// <summary>A parsed bot command.</summary>
/// <param name="Intent">What the requester wants.</param>
/// <param name="Review">Set only when <paramref name="Intent"/> is <see cref="CommandIntent.Review"/>.</param>
/// <param name="Text">The request text after the bot mention, trimmed. Untrusted.</param>
/// <param name="Clarification">A short clarifying question when the intent is unclear.</param>
public sealed record ReviewCommand(
    CommandIntent Intent,
    ReviewRequest? Review,
    string Text,
    string? Clarification = null);

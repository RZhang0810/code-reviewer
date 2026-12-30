namespace CodeReviewer.Commands;

/// <summary>One word of a command phrase.</summary>
/// <param name="Word">Lowercase word without surrounding punctuation.</param>
/// <param name="Start">Where the original word starts in the phrase.</param>
internal sealed record PhraseToken(string Word, int Start);

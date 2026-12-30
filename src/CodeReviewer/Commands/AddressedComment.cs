namespace CodeReviewer.Commands;

/// <summary>A comment that starts with the bot mention. All text is untrusted.</summary>
/// <param name="Instruction">The text after the mention without quotes and code blocks. Commands are read only from here.</param>
/// <param name="FullText">The same text with quotes and code blocks, which can be part of a question.</param>
/// <param name="Fresh">
/// True only when the word directly after the mention is <c>fresh</c>. That word is not part of the texts.
/// </param>
internal sealed record AddressedComment(string Instruction, string FullText, bool Fresh);

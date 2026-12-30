namespace CodeReviewer.Commands;

/// <summary>A command cannot be handled yet, for example because GitLab does not show its discussion. Try it again later.</summary>
internal sealed class CommandNotReadyException(string message) : Exception(message);

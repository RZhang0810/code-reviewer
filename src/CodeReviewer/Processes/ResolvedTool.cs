namespace CodeReviewer.Processes;

/// <summary>An absolute executable path plus fixed leading arguments, for example node.exe with a script path.</summary>
public sealed record ResolvedTool(string FileName, IReadOnlyList<string> PrefixArguments);

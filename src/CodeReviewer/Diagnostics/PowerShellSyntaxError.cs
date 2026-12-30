namespace CodeReviewer.Diagnostics;

/// <summary>One parser error as reported by the trusted parser script.</summary>
internal sealed record PowerShellSyntaxError(int Id, int Line, string ErrorId, string Message);

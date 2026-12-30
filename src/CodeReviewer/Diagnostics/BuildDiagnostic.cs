namespace CodeReviewer.Diagnostics;

/// <summary>One raw MSBuild message. The path is repository-relative, or null when no file is known.</summary>
internal sealed record BuildDiagnostic(string? Path, int? Line, bool IsError, string Code, string Message);

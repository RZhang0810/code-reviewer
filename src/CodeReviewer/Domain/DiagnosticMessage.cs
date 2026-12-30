namespace CodeReviewer.Domain;

/// <summary>One sanitized compiler or parser message.</summary>
public sealed record DiagnosticMessage(
    string? Path,
    int? Line,
    string Severity,
    string Code,
    string Message,
    DiagnosticProvenance Provenance);

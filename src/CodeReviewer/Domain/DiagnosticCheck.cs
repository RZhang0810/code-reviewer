namespace CodeReviewer.Domain;

/// <summary>The result of one check, such as a .NET build or PowerShell syntax parsing.</summary>
public sealed record DiagnosticCheck(
    string Name,
    DiagnosticState State,
    string Summary,
    bool Required,
    IReadOnlyList<DiagnosticMessage> Messages);

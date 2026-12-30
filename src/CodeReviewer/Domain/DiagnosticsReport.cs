namespace CodeReviewer.Domain;

public sealed record DiagnosticsReport(IReadOnlyList<DiagnosticCheck> Checks)
{
    public static DiagnosticsReport Empty { get; } = new([]);
}

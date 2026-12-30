namespace CodeReviewer.Domain;

public enum DiagnosticState
{
    NotApplicable,
    Passed,
    Failed,

    /// <summary>The check could not run, for example because Docker is stopped.</summary>
    Skipped
}

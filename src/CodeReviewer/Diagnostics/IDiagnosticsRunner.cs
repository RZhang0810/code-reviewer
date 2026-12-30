using CodeReviewer.Checkout;

namespace CodeReviewer.Diagnostics;

/// <summary>
/// Runs the checks that apply to the changed files. .NET builds run only in a throwaway Docker container without a
/// network, credentials or write access to the source. PowerShell files are parsed and never executed. No tests run.
/// </summary>
public interface IDiagnosticsRunner
{
    /// <summary>Never throws for a failed or unavailable check. It reports the check as Failed or Skipped with a reason.</summary>
    Task<DiagnosticsReport> RunAsync(
        ProjectContext project,
        ICheckoutLease lease,
        ChangeSet changes,
        string baseSha,
        CancellationToken cancellationToken);

    /// <summary>Describes for <c>doctor</c> whether Docker and the SDK image are available. It starts nothing.</summary>
    Task<string> DescribeAvailabilityAsync(CancellationToken cancellationToken);
}

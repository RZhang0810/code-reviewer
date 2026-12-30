namespace CodeReviewer.Diagnostics;

/// <summary>The result of building one commit.</summary>
/// <param name="Diagnostics">Messages about the source, without those that only describe the container.</param>
/// <param name="Reason">
/// Why the build was unavailable, or which part of a failed build could not be checked. Safe to publish after escaping.
/// </param>
/// <param name="Complete">False when a restore failure or a message limit may hide other messages.</param>
internal sealed record BuildResult(
    BuildOutcome Outcome,
    IReadOnlyList<BuildDiagnostic> Diagnostics,
    string? Reason,
    bool Complete)
{
    public static BuildResult Unavailable(string reason) => new(BuildOutcome.Unavailable, [], reason, false);
}

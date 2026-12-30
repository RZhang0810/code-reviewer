namespace CodeReviewer.Diagnostics;

/// <summary>The solution or projects to build.</summary>
/// <param name="Paths">Repository-relative paths. Empty when nothing suitable was found.</param>
/// <param name="OmittedCount">Affected projects left out because of the limit.</param>
internal sealed record BuildTargets(IReadOnlyList<string> Paths, int OmittedCount);

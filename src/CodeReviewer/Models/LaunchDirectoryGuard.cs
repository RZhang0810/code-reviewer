namespace CodeReviewer.Models;

/// <summary>
/// Finds agent configuration directly in the launch directory. The CLIs ignore the checkout below it, but <c>agy</c>
/// and <c>codex</c> read these names where they start. The application never creates them, so a file with such a name
/// was left by an earlier turn, possibly on the instruction of merge request content.
/// </summary>
internal static class LaunchDirectoryGuard
{
    private static readonly string[] ConfigurationNames =
    [
        ".agents",
        ".agent",
        "_agents",
        "_agent",
        ".codex",
        ".gemini",
        "AGENTS.md",
        "AGENTS.override.md",
        "GEMINI.md"
    ];

    /// <summary>Returns the first name found, or null.</summary>
    public static string? FindConfiguration(string launchDirectory) =>
        ConfigurationNames.FirstOrDefault(name => Path.Exists(Path.Combine(launchDirectory, name)));
}

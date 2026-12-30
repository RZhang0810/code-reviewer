namespace CodeReviewer.Hosting;

/// <summary>Decides which settings problems stop the host.</summary>
internal static class StartupPolicy
{
    /// <summary>
    /// No review can work without these. A problem with the tunnel, builds, a tool or one GitLab instance only limits
    /// what the host can do, so it is reported and the rest keeps running.
    /// </summary>
    private static readonly string[] EssentialSettings = ["webhook", "models", "limits", "retention", "workspaceRoot"];

    public static bool PreventsAllWork(SettingsProblem problem) =>
        problem.Project is null
        && EssentialSettings.Any(name => problem.Setting.StartsWith(name, StringComparison.OrdinalIgnoreCase));
}

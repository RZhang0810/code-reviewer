namespace CodeReviewer.Processes;

/// <summary>Names accepted by <see cref="IToolLocator"/> and in <see cref="ReviewerSettings.Executables"/>.</summary>
internal static class KnownTools
{
    public const string Git = "git";
    public const string Agy = "agy";
    public const string Claude = "claude";
    public const string Codex = "codex";
    public const string Ngrok = "ngrok";
    public const string Docker = "docker";
    public const string PowerShell = "pwsh";

    public static IReadOnlyList<string> Names { get; } = [Git, Agy, Claude, Codex, Ngrok, Docker, PowerShell];
}

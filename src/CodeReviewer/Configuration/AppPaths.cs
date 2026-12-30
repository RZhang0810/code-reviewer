namespace CodeReviewer.Configuration;

/// <summary>Fixed locations under the application data directory. None depend on the working directory.</summary>
public sealed class AppPaths
{
    public const string DataDirectoryVariable = "CODE_REVIEWER_DATA";

    public AppPaths(string dataDirectory, string? workspaceRoot = null)
    {
        DataDirectory = Path.GetFullPath(dataDirectory);
        WorkspaceRoot = string.IsNullOrWhiteSpace(workspaceRoot)
            ? Path.Combine(DataDirectory, "workspaces")
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(workspaceRoot));
    }

    public string DataDirectory { get; }
    public string WorkspaceRoot { get; }
    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public string DatabaseFile => Path.Combine(DataDirectory, "reviewer.db");
    public string SecretsDirectory => Path.Combine(DataDirectory, "secrets");
    public string ToolsDirectory => Path.Combine(DataDirectory, "tools");
    public string TemporaryDirectory => Path.Combine(DataDirectory, "temp");
    public string HostLockFile => Path.Combine(DataDirectory, "host.lock");

    /// <summary>Uses the environment variable when set, otherwise <c>%LOCALAPPDATA%\CodeReviewer</c>.</summary>
    public static string ResolveDataDirectory()
    {
        string? configured = Environment.GetEnvironmentVariable(DataDirectoryVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(Environment.ExpandEnvironmentVariables(configured));
        }

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(local, "CodeReviewer");
    }
}

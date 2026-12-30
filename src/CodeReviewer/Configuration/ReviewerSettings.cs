namespace CodeReviewer.Configuration;

/// <summary>The local settings file. It names secrets by reference and never contains a secret value.</summary>
public sealed class ReviewerSettings
{
    /// <summary>GitLab instances by stable key, for example <c>main</c>.</summary>
    public Dictionary<string, GitLabInstanceSettings> Instances { get; set; } = [];
    public WebhookSettings Webhook { get; set; } = new();
    public TunnelSettings Tunnel { get; set; } = new();

    /// <summary>Optional absolute paths by tool name: git, agy, claude, codex, ngrok, docker, pwsh. Environment variables are expanded.</summary>
    public Dictionary<string, string> Executables { get; set; } = [];
    public ModelSettings Models { get; set; } = new();
    public LimitSettings Limits { get; set; } = new();
    public RetentionSettings Retention { get; set; } = new();
    public BuildSettings Build { get; set; } = new();
    public ProjectDefaults ProjectDefaults { get; set; } = new();
    public List<ProjectSettings> Projects { get; set; } = [];

    /// <summary>Root for merge request checkouts. Defaults to <c>workspaces</c> under the data directory.</summary>
    public string? WorkspaceRoot { get; set; }
}

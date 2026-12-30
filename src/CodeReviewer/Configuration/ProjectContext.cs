namespace CodeReviewer.Configuration;

/// <summary>
/// A configured project with its effective policy. Runtime state (bot identity and health) is replaced atomically
/// by the project activator, so readers always see a consistent value.
/// </summary>
public sealed class ProjectContext
{
    private volatile ProjectRuntimeState _runtime = ProjectRuntimeState.NotActivated;

    public ProjectContext(ProjectSettings settings, ProjectDefaults defaults, Uri baseUrl)
    {
        Settings = settings;
        Key = new ProjectKey(settings.Instance, settings.ProjectId);
        BaseUrl = baseUrl;
        AllowedRequesterIds = (settings.AllowedRequesterIds ?? defaults.AllowedRequesterIds).ToHashSet();
        MinimumAccessLevel = settings.MinimumAccessLevel ?? defaults.MinimumAccessLevel;
        Ci = settings.Ci ?? defaults.Ci;
    }

    public ProjectKey Key { get; }
    public ProjectSettings Settings { get; }
    public string Alias => Settings.Alias;

    /// <summary>Trusted GitLab base URL, always ending in a slash and keeping any port and subpath.</summary>
    public Uri BaseUrl { get; }
    public IReadOnlySet<long> AllowedRequesterIds { get; }
    public int MinimumAccessLevel { get; }
    public CiPolicy Ci { get; }

    public ProjectRuntimeState Runtime
    {
        get => _runtime;
        set => _runtime = value;
    }

    /// <summary>The verified bot identity. Throws when the project has not been activated.</summary>
    public BotIdentity Bot => Runtime.Bot
        ?? throw new InvalidOperationException($"Project '{Alias}' has no verified bot identity.");

    public bool IsReady => Runtime.IsReady;
}

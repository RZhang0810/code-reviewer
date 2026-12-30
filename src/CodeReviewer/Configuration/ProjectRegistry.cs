using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using CodeReviewer.Secrets;

namespace CodeReviewer.Configuration;

/// <summary>
/// Builds the usable projects on first use, so that creating the service container stays free of file access. The
/// result does not change until the application restarts.
/// </summary>
internal sealed class ProjectRegistry(ReviewerSettings settings, ISettingsStore settingsStore, ISecretStore secrets)
    : IProjectRegistry
{
    private const string SigningTokenPrefix = "whsec_";

    private readonly Lazy<Snapshot> _snapshot = new(() => Build(settings, settingsStore, secrets));

    public IReadOnlyList<ProjectContext> Projects => _snapshot.Value.Projects;

    public IReadOnlyList<SettingsProblem> Problems => _snapshot.Value.Problems;

    public bool TryGet(ProjectKey key, [NotNullWhen(true)] out ProjectContext? project)
    {
        project = Projects.FirstOrDefault(candidate => candidate.Key == key);
        return project is not null;
    }

    public bool TryGetByRoute(string routeKey, [NotNullWhen(true)] out ProjectContext? project)
    {
        project = Projects.FirstOrDefault(
            candidate => string.Equals(candidate.Settings.RouteKey, routeKey, StringComparison.Ordinal));
        return project is not null;
    }

    public bool TryGetByUnroutedId(long projectId, [NotNullWhen(true)] out ProjectContext? project)
    {
        ProjectContext[] matches = Projects
            .Where(candidate => candidate.Settings.RouteKey is null && candidate.Key.ProjectId == projectId)
            .ToArray();
        project = matches.Length == 1 ? matches[0] : null;
        return project is not null;
    }

    private static Snapshot Build(ReviewerSettings settings, ISettingsStore settingsStore, ISecretStore secrets)
    {
        List<SettingsProblem> problems = [.. settingsStore.Validate(settings)];
        HashSet<ProjectKey> invalid = problems.Select(problem => problem.Project).OfType<ProjectKey>().ToHashSet();

        List<ProjectContext> projects = [];
        foreach (ProjectSettings project in settings.Projects.Where(project => project.Enabled))
        {
            ProjectKey key = new(project.Instance, project.ProjectId);
            if (invalid.Contains(key))
            {
                continue;
            }

            SettingsProblem[] secretProblems = [.. FindSecretProblems(project, key, secrets)];
            problems.AddRange(secretProblems);
            if (secretProblems.Length == 0
                && GitLabBaseUrl.TryParse(settings.Instances[project.Instance].BaseUrl, out Uri? baseUrl, out _))
            {
                projects.Add(new ProjectContext(project, settings.ProjectDefaults, baseUrl));
            }
        }

        return new Snapshot(projects, problems);
    }

    private static IEnumerable<SettingsProblem> FindSecretProblems(
        ProjectSettings project,
        ProjectKey key,
        ISecretStore secrets)
    {
        if (secrets.TryRead(project.AccessTokenRef) is null)
        {
            yield return CreateMissing(project, key, project.AccessTokenRef, "project access token", secrets);
        }

        string? webhookToken = secrets.TryRead(project.SigningTokenRef);
        if (webhookToken is null)
        {
            yield return CreateMissing(project, key, project.SigningTokenRef, "webhook token", secrets);
        }
        else if (project.Authentication == WebhookAuthentication.Signed && !IsSigningToken(webhookToken))
        {
            yield return new SettingsProblem(
                project.SigningTokenRef,
                $"The stored webhook token of project '{project.Alias}' is not a GitLab signing token, which starts with "
                + $"{SigningTokenPrefix}. Run 'projects configure {project.Alias}' to replace it.",
                key);
        }
    }

    private static SettingsProblem CreateMissing(
        ProjectSettings project,
        ProjectKey key,
        string reference,
        string description,
        ISecretStore secrets)
    {
        string state = secrets.Exists(reference) ? "cannot be decrypted by this Windows account" : "is not stored";
        return new SettingsProblem(
            reference,
            $"The {description} of project '{project.Alias}' {state}. Run 'projects configure {project.Alias}' to set it.",
            key);
    }

    private static bool IsSigningToken(string token)
    {
        if (!token.StartsWith(SigningTokenPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        ReadOnlySpan<char> key = token.AsSpan(SigningTokenPrefix.Length);
        return key.Length > 0 && Base64.IsValid(key);
    }

    private sealed record Snapshot(IReadOnlyList<ProjectContext> Projects, IReadOnlyList<SettingsProblem> Problems);
}

using System.Text.RegularExpressions;
using CodeReviewer.Review;

namespace CodeReviewer.Configuration;

/// <summary>
/// Checks each enabled project and conflicts between projects. Every problem carries the project it disables. Disabled
/// projects still count in conflicts, because a shared credential or name is wrong either way.
/// </summary>
internal sealed partial class ProjectSettingsValidator(ReviewerSettings settings, IReadOnlySet<string> invalidInstances)
{
    private const int MinimumRole = 10;
    private const int MaximumRole = 50;
    private const int MaxTextAliasLength = 100;

    private readonly List<SettingsProblem> _problems = [];

    public IReadOnlyList<SettingsProblem> Validate()
    {
        if (!settings.Projects.Any(project => project.Enabled))
        {
            _problems.Add(new SettingsProblem("projects", "No enabled project is configured."));
        }

        foreach (ProjectSettings project in settings.Projects.Where(project => project.Enabled))
        {
            ValidateIdentity(project);
            ValidateSecretReferences(project);
            ValidateRequesters(project);
            ValidatePolicy(project);
        }

        ReportConflicts();
        return _problems;
    }

    private void ValidateIdentity(ProjectSettings project)
    {
        if (!settings.Instances.ContainsKey(project.Instance))
        {
            Add(project, "instance", $"The instance '{project.Instance}' is not defined in instances.");
        }
        else if (invalidInstances.Contains(project.Instance))
        {
            Add(project, "instance", $"The instance '{project.Instance}' has invalid settings.");
        }

        if (project.ProjectId <= 0)
        {
            Add(project, "projectId", "Set the numeric GitLab project ID.");
        }

        if (!SafeName.IsValid(project.Alias))
        {
            Add(project, "alias", $"The alias is not valid. {SafeName.Rule}");
        }

        if (project.RouteKey is string routeKey && !RouteKeyPattern().IsMatch(routeKey))
        {
            Add(
                project,
                "routeKey",
                "Use one URL path segment of letters, digits, dots, hyphens, underscores or tildes, or remove the setting.");
        }
    }

    private void ValidateSecretReferences(ProjectSettings project)
    {
        if (!SafeName.IsValid(project.AccessTokenRef))
        {
            Add(project, "accessTokenRef", $"Name the secret that holds the project access token. {SafeName.Rule}");
        }

        if (!SafeName.IsValid(project.SigningTokenRef))
        {
            Add(project, "signingTokenRef", $"Name the secret that holds the webhook token. {SafeName.Rule}");
        }

        if (!Enum.IsDefined(project.Authentication))
        {
            Add(project, "authentication", $"Use one of: {string.Join(", ", Enum.GetNames<WebhookAuthentication>())}.");
        }
    }

    private void ValidateRequesters(ProjectSettings project)
    {
        List<long> requesters = project.AllowedRequesterIds ?? settings.ProjectDefaults.AllowedRequesterIds;
        if (requesters.Count == 0)
        {
            Add(
                project,
                "allowedRequesterIds",
                "Nobody may use the bot. Add a numeric GitLab user ID here or in projectDefaults.allowedRequesterIds.");
        }
        else if (requesters.Any(id => id <= 0))
        {
            Add(project, "allowedRequesterIds", "Use positive numeric GitLab user IDs.");
        }

        int minimum = project.MinimumAccessLevel ?? settings.ProjectDefaults.MinimumAccessLevel;
        if (minimum is < MinimumRole or > MaximumRole)
        {
            Add(
                project,
                "minimumAccessLevel",
                $"Use a GitLab access level from {MinimumRole} to {MaximumRole}, for example 40 for Maintainer. "
                + "A value from projectDefaults applies when the project has none.");
        }
    }

    private void ValidatePolicy(ProjectSettings project)
    {
        if (!Enum.IsDefined(project.Ci ?? settings.ProjectDefaults.Ci))
        {
            Add(project, "ci", $"Use one of: {string.Join(", ", Enum.GetNames<CiPolicy>())}.");
        }

        if (project is { AutoMerge: true, AutoApprove: false })
        {
            Add(project, "autoMerge", "The bot merges only what it approved. Turn on autoApprove too, or turn off autoMerge.");
        }

        if (project.TextAlias is string alias && !IsMention(alias))
        {
            Add(project, "textAlias", "Use one word without spaces, such as @reviewer, or remove the setting.");
        }

        foreach (string category in project.BlockingP2Categories.Keys)
        {
            if (FindingCategories.Find(category) is null)
            {
                Add(
                    project,
                    "blockingP2Categories",
                    $"Unknown category '{category}'. Valid categories are {string.Join(", ", FindingCategories.All)}.");
            }
        }

        if (project.BlockingP2Categories.Values.Any(string.IsNullOrWhiteSpace))
        {
            Add(project, "blockingP2Categories", "Every blocking category needs a documented policy reason.");
        }

        if (!project.StandardsPaths.All(IsRepositoryPath))
        {
            Add(project, "standardsPaths", "Use paths relative to the repository root with forward slashes.");
        }
    }

    private void ReportConflicts()
    {
        ReportShared(
            "projectId",
            project => $"{project.Instance}/{project.ProjectId}",
            "Another entry has the same instance and project ID.");
        ReportShared("alias", project => project.Alias, "Another project has the same alias.");
        ReportShared("routeKey", project => project.RouteKey, "Another project has the same route key.");
        ReportSharedSecretReferences();
        ReportAmbiguousProjectIds();
    }

    private void ReportShared(string setting, Func<ProjectSettings, string?> selector, string message)
    {
        // Names are compared without case so that two entries never look alike or share a file name.
        IEnumerable<ProjectSettings> shared = settings.Projects
            .Where(project => !string.IsNullOrEmpty(selector(project)))
            .GroupBy(selector, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group);
        foreach (ProjectSettings project in shared.Where(project => project.Enabled))
        {
            Add(project, setting, message);
        }
    }

    /// <summary>
    /// Each reference may be used once in the whole file. Otherwise a project could act with another project's bot, or a
    /// webhook or tunnel token could be sent to the GitLab API.
    /// </summary>
    private void ReportSharedSecretReferences()
    {
        List<string> references = [settings.Tunnel.AuthtokenRef];
        references.AddRange(settings.Projects.SelectMany(
            project => new[] { project.AccessTokenRef, project.SigningTokenRef }));
        HashSet<string> shared = references
            .Where(reference => !string.IsNullOrEmpty(reference))
            .GroupBy(reference => reference, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (ProjectSettings project in settings.Projects.Where(project => project.Enabled))
        {
            ReportSharedReference(project, "accessTokenRef", project.AccessTokenRef, shared);
            ReportSharedReference(project, "signingTokenRef", project.SigningTokenRef, shared);
        }
    }

    private void ReportSharedReference(ProjectSettings project, string setting, string reference, HashSet<string> shared)
    {
        if (shared.Contains(reference))
        {
            Add(
                project,
                setting,
                $"The secret reference '{reference}' is used more than once. Every project needs its own access token "
                + "and its own webhook token.");
        }
    }

    private void ReportAmbiguousProjectIds()
    {
        IEnumerable<ProjectSettings> ambiguous = settings.Projects
            .Where(project => project.Enabled && project.RouteKey is null)
            .GroupBy(project => project.ProjectId)
            .Where(group => group.DistinctBy(project => project.Instance, StringComparer.Ordinal).Count() > 1)
            .SelectMany(group => group);
        foreach (ProjectSettings project in ambiguous)
        {
            Add(
                project,
                "routeKey",
                "A project on another instance has the same numeric ID, so a webhook cannot be matched. Set a route key.");
        }
    }

    private void Add(ProjectSettings project, string setting, string message)
    {
        ProjectKey key = new(project.Instance, project.ProjectId);
        string label = string.IsNullOrWhiteSpace(project.Alias) ? key.ToString() : project.Alias;
        _problems.Add(new SettingsProblem($"projects[{label}].{setting}", message, key));
    }

    private static bool IsMention(string alias) =>
        alias.Length is > 0 and <= MaxTextAliasLength
        && !alias.Any(character => char.IsWhiteSpace(character) || char.IsControl(character));

    private static bool IsRepositoryPath(string path) =>
        !string.IsNullOrWhiteSpace(path)
        && !path.AsSpan().ContainsAny('\\', ':')
        && path.TrimEnd('/').Split('/').All(segment => segment.Length > 0 && segment is not ("." or ".."));

    [GeneratedRegex(@"\A(?!\.{1,2}\z)[A-Za-z0-9._~-]{1,100}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RouteKeyPattern();
}

namespace CodeReviewer.Cli;

/// <summary>Finds the settings entry that a command names by its alias.</summary>
internal static class ProjectLookup
{
    public static bool HasAlias(ProjectSettings project, string alias) =>
        project.Alias.Equals(alias, StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns null after reporting why no single project matches.</summary>
    public static ProjectSettings? Find(ReviewerSettings settings, string alias)
    {
        List<ProjectSettings> matches = settings.Projects.Where(project => HasAlias(project, alias)).ToList();
        if (matches.Count == 1)
        {
            return matches[0];
        }

        Console.Error.WriteLine(matches.Count == 0
            ? $"No project has the alias '{alias}'. Run 'projects list' to see all of them."
            : $"More than one project has the alias '{alias}'. Give each its own alias in settings.json first.");
        return null;
    }
}

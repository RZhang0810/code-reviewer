using CodeReviewer.GitLab;
using CodeReviewer.Hosting;

namespace CodeReviewer.Cli;

/// <summary>Checks changed project settings and tokens against GitLab without changing anything there.</summary>
internal sealed class ProjectVerifier(AppPaths paths)
{
    /// <summary>
    /// Uses a separate container, because the services of the running command still hold the settings from before the
    /// change.
    /// </summary>
    public async Task<ProjectRuntimeState> VerifyAsync(
        ReviewerSettings settings,
        ProjectKey key,
        CancellationToken cancellationToken)
    {
        await using ServiceProvider services = ReviewerServices.CreateForCommands(paths, settings);
        IProjectRegistry registry = services.GetRequiredService<IProjectRegistry>();
        if (!registry.TryGet(key, out ProjectContext? project))
        {
            return CreateInvalid(registry, key);
        }

        IProjectActivator activator = services.GetRequiredService<IProjectActivator>();
        return await activator.ActivateAsync(project, cancellationToken);
    }

    private static ProjectRuntimeState CreateInvalid(IProjectRegistry registry, ProjectKey key)
    {
        IEnumerable<string> problems = registry.Problems
            .Where(problem => problem.Project == key)
            .Select(problem => $"{problem.Setting}: {problem.Message}");
        return new ProjectRuntimeState(false, string.Join(" ", problems), false, null, null);
    }
}

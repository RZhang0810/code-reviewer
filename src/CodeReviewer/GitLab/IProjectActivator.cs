namespace CodeReviewer.GitLab;

/// <summary>
/// Resolves the bot identity with <c>GET /api/v4/user</c>, confirms access to the configured numeric project ID and
/// stores the result in <see cref="ProjectContext.Runtime"/>. A failure affects only that project.
/// </summary>
public interface IProjectActivator
{
    Task<ProjectRuntimeState> ActivateAsync(ProjectContext project, CancellationToken cancellationToken);
}

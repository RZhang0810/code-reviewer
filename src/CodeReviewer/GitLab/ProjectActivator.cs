using System.Net;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.GitLab;

/// <summary>The caller reports the resulting state. Only findings that do not show in that state are logged here.</summary>
internal sealed class ProjectActivator(IGitLabClientFactory clients, ILogger<ProjectActivator> logger)
    : IProjectActivator
{
    /// <summary>GitLab's Reporter role, the lowest one that can read the code of a private project.</summary>
    private const int ReporterAccessLevel = 20;

    public async Task<ProjectRuntimeState> ActivateAsync(ProjectContext project, CancellationToken cancellationToken)
    {
        ProjectRuntimeState state = await ResolveAsync(project, cancellationToken);
        project.Runtime = state;
        return state;
    }

    private async Task<ProjectRuntimeState> ResolveAsync(ProjectContext project, CancellationToken cancellationToken)
    {
        try
        {
            return await VerifyAsync(project, cancellationToken);
        }
        catch (GitLabException exception)
        {
            return IsPermanent(exception.Failure)
                ? Rejected(Describe(project, exception))
                : Unavailable(project, exception.Message);
        }
        catch (Exception exception) when (exception is not OperationCanceledException
            || !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Activation of project {Project} failed unexpectedly.", project.Alias);
            return Unavailable(project, $"Activation failed unexpectedly ({exception.GetType().Name}).");
        }
    }

    private async Task<ProjectRuntimeState> VerifyAsync(ProjectContext project, CancellationToken cancellationToken)
    {
        IGitLabClient client = clients.Create(project);
        GitLabUser user = await client.GetCurrentUserAsync(cancellationToken);
        if (user.Id <= 0 || string.IsNullOrWhiteSpace(user.Username))
        {
            return Rejected("GitLab did not return an ID and username for the access token.");
        }

        GitLabProject gitLabProject = await client.GetProjectAsync(cancellationToken);
        if (gitLabProject.Id != project.Key.ProjectId)
        {
            return Rejected($"GitLab returned project {gitLabProject.Id} instead of {project.Key.ProjectId}.");
        }

        if (gitLabProject.Archived)
        {
            return Rejected("The GitLab project is archived.");
        }

        if (!user.Bot)
        {
            logger.LogWarning(
                "The access token of project {Project} belongs to {Username}, which GitLab does not report as a bot. Use a project access token.",
                project.Alias,
                user.Username);
        }

        await WarnAboutRoleAsync(client, user, cancellationToken);
        return new ProjectRuntimeState(
            IsReady: true,
            Problem: null,
            Retryable: false,
            new BotIdentity(user.Id, user.Username),
            gitLabProject.PathWithNamespace);
    }

    /// <summary>A low role is only reported, because a custom role can still allow everything the reviewer needs.</summary>
    private async Task WarnAboutRoleAsync(IGitLabClient client, GitLabUser user, CancellationToken cancellationToken)
    {
        try
        {
            GitLabMember? member = await client.GetMemberAsync(user.Id, cancellationToken);
            if (member is null || member.AccessLevel < ReporterAccessLevel)
            {
                logger.LogWarning(
                    "The bot of project {Project} has access level {AccessLevel}. It needs at least Reporter ({Reporter}).",
                    client.Project.Alias,
                    member?.AccessLevel ?? 0,
                    ReporterAccessLevel);
            }
        }
        catch (GitLabException exception)
        {
            logger.LogWarning(
                "The role of the bot in project {Project} could not be checked: {Problem}",
                client.Project.Alias,
                exception.Message);
        }
    }

    private static bool IsPermanent(GitLabFailure failure) => failure is GitLabFailure.Unauthorized
        or GitLabFailure.Forbidden
        or GitLabFailure.NotFound
        or GitLabFailure.Invalid
        or GitLabFailure.Conflict;

    private static string Describe(ProjectContext project, GitLabException exception)
    {
        string reference = project.Settings.AccessTokenRef;
        return exception.StatusCode switch
        {
            HttpStatusCode.Unauthorized =>
                $"GitLab rejected access token '{reference}'. It may be expired or revoked. {exception.Message}",
            HttpStatusCode.Forbidden =>
                $"Access token '{reference}' has too little access. It needs the api scope. {exception.Message}",
            HttpStatusCode.NotFound =>
                $"GitLab project {project.Key.ProjectId} was not found with access token '{reference}'. {exception.Message}",
            _ => exception.Message
        };
    }

    private static ProjectRuntimeState Rejected(string problem) =>
        new(IsReady: false, problem, Retryable: false, Bot: null, PathWithNamespace: null);

    /// <summary>Keeps an identity that was verified earlier, because running work may still need it.</summary>
    private static ProjectRuntimeState Unavailable(ProjectContext project, string problem) => new(
        IsReady: false,
        problem,
        Retryable: true,
        project.Runtime.Bot,
        project.Runtime.PathWithNamespace);
}

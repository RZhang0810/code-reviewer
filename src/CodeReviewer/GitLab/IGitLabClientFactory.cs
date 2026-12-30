namespace CodeReviewer.GitLab;

public interface IGitLabClientFactory
{
    /// <summary>
    /// Creates a client bound to one project's trusted URL and its own access token. Throws
    /// <see cref="GitLabException"/> with <see cref="GitLabFailure.Unauthorized"/> when the token is not stored.
    /// </summary>
    IGitLabClient Create(ProjectContext project);
}

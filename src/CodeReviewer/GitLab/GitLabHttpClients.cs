namespace CodeReviewer.GitLab;

/// <summary>Names of the configured HTTP clients.</summary>
internal static class GitLabHttpClients
{
    /// <summary>Requests to the configured GitLab instance. GitLabConnection adds the project token to each one.</summary>
    public const string Api = "GitLab";

    /// <summary>Downloads from object storage after a GitLab redirect. These requests never carry a token.</summary>
    public const string Storage = "GitLabStorage";
}

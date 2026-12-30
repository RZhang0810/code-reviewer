namespace CodeReviewer.Cli;

/// <summary>Builds the address that belongs into a project's GitLab webhook.</summary>
internal static class WebhookAddress
{
    public static string GetPath(ReviewerSettings settings, ProjectSettings project)
    {
        string path = settings.Webhook.Path.TrimEnd('/');
        return project.RouteKey is null ? path : $"{path}/{project.RouteKey}";
    }

    /// <summary>Returns null while the public domain is not configured.</summary>
    public static string? GetUrl(ReviewerSettings settings, ProjectSettings project)
    {
        string domain = settings.Tunnel.Domain.Trim();
        return domain.Length == 0 ? null : $"https://{domain}{GetPath(settings, project)}";
    }
}

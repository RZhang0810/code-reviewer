using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Recovery;

/// <summary>Reports locally when GitLab stopped delivering to this service. It never changes a webhook.</summary>
internal sealed class WebhookHealthCheck(IGitLabClientFactory clients, ReviewerSettings settings, ProblemLog problems)
{
    public async Task RunAsync(ProjectContext project, CancellationToken cancellationToken)
    {
        IReadOnlyList<GitLabWebhook>? webhooks = await clients.Create(project).ListWebhooksAsync(cancellationToken);
        foreach (GitLabWebhook webhook in webhooks?.Where(IsOurs) ?? [])
        {
            string subject = $"webhook {webhook.Id}";
            if (FindProblem(webhook) is string problem)
            {
                problems.Report(project, subject, problem);
            }
            else
            {
                problems.Clear(project, subject);
            }
        }
    }

    /// <summary>Other integrations have their own webhooks. The URL is only compared, never logged or requested.</summary>
    private bool IsOurs(GitLabWebhook webhook) =>
        Uri.TryCreate(webhook.Url, UriKind.Absolute, out Uri? url)
        && string.Equals(url.IdnHost, settings.Tunnel.Domain, StringComparison.OrdinalIgnoreCase)
        && url.AbsolutePath.StartsWith(settings.Webhook.Path, StringComparison.OrdinalIgnoreCase);

    private static string? FindProblem(GitLabWebhook webhook) => webhook.AlertStatus switch
    {
        "disabled" => "GitLab disabled this webhook after repeated failures. Send a test request from the project's webhook settings to enable it again.",
        "temporarily_disabled" => "GitLab paused this webhook after failed deliveries and resumes it on its own. Mentions are found by polling until then.",
        _ => webhook.NoteEvents ? null : "This webhook does not send comment events, so mentions are only found by polling."
    };
}

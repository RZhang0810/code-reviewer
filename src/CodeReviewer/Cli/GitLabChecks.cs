using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Cli;

/// <summary>Doctor checks that read from GitLab with the token of each project. They change nothing there.</summary>
internal sealed class GitLabChecks(
    ReviewerSettings settings,
    IProjectRegistry registry,
    IProjectActivator activator,
    IGitLabClientFactory clients,
    TimeProvider timeProvider)
{
    private const string WorkingAlertStatus = "executable";

    /// <summary>GitLab's Developer role, the lowest one that can merge. Protected branches often need Maintainer (40).</summary>
    private const int DeveloperAccessLevel = 30;

    public async Task CheckAsync(DoctorReport report, CancellationToken cancellationToken)
    {
        foreach (ProjectSettings disabled in settings.Projects.Where(project => !project.Enabled))
        {
            report.Info($"project {disabled.Alias}", "Disabled in the settings.");
        }

        foreach (ProjectContext project in registry.Projects)
        {
            ProjectRuntimeState state = await activator.ActivateAsync(project, cancellationToken);
            if (!state.IsReady)
            {
                report.Fail($"project {project.Alias}", state.Problem ?? "GitLab did not accept the project's settings.");
                continue;
            }

            string ci = project.Ci == CiPolicy.Required ? "CI required" : "CI not required";
            report.Ok($"project {project.Alias}", $"Bot @{state.Bot?.Username} in {state.PathWithNamespace}, {ci}.");
            await CheckWebhookAsync(report, project, cancellationToken);
            if (project.Settings.AutoMerge)
            {
                await CheckMergingAsync(report, project, cancellationToken);
            }
        }
    }

    /// <summary>Only a merge request shows whether the bot may merge into its target branch, so this finds the general limits.</summary>
    private async Task CheckMergingAsync(DoctorReport report, ProjectContext project, CancellationToken cancellationToken)
    {
        string subject = $"merging {project.Alias}";
        try
        {
            IGitLabClient client = clients.Create(project);
            GitLabProject settings = await client.GetProjectAsync(cancellationToken);
            GitLabMember? bot = await client.GetMemberAsync(project.Bot.UserId, cancellationToken);
            string? problem = settings switch
            {
                { SquashOption: null or "" or "never" } => "The project does not allow squashing, so the bot never merges here.",
                { MergeTrainsEnabled: true } => "The project uses merge trains, so the bot never merges here.",
                _ when bot is null || bot.AccessLevel < DeveloperAccessLevel =>
                    $"The bot has access level {bot?.AccessLevel ?? 0}. Merging needs at least Developer ({DeveloperAccessLevel}).",
                _ => null
            };
            if (problem is not null)
            {
                report.Warn(subject, problem);
                return;
            }

            string branch = project.Settings.DeleteSourceBranch ? "deletes" : "keeps";
            report.Ok(
                subject,
                $"The bot squashes and merges what it approved and {branch} the source branch. Its access level is "
                + $"{bot!.AccessLevel}. A protected target branch can need a higher one.");
        }
        catch (GitLabException exception)
        {
            report.Warn(subject, $"The project's merge settings could not be read. {exception.Message}");
        }
    }

    private async Task CheckWebhookAsync(
        DoctorReport report,
        ProjectContext project,
        CancellationToken cancellationToken)
    {
        if (WebhookAddress.GetUrl(settings, project.Settings) is not string url)
        {
            return;
        }

        string subject = $"webhook {project.Alias}";
        try
        {
            IReadOnlyList<GitLabWebhook>? webhooks = await clients.Create(project).ListWebhooksAsync(cancellationToken);
            Report(report, subject, url, webhooks);
        }
        catch (GitLabException exception)
        {
            report.Warn(subject, $"Its state could not be read. {exception.Message}");
        }
    }

    private void Report(DoctorReport report, string subject, string url, IReadOnlyList<GitLabWebhook>? webhooks)
    {
        if (webhooks is null)
        {
            report.Info(subject, "The bot's role cannot see webhooks. Check Settings > Webhooks in GitLab yourself.");
            return;
        }

        List<GitLabWebhook> matches = webhooks.Where(webhook => HasAddress(webhook, url)).ToList();
        string? problem = matches.Count switch
        {
            0 => $"No webhook of the project has the URL {url}. Add it, or change the URL of the existing one.",
            1 => FindProblem(matches[0]),
            _ => $"{matches.Count} webhooks have the URL {url}. Keep only one of them."
        };
        if (problem is null)
        {
            report.Ok(subject, $"{url} receives comment events.");
        }
        else
        {
            report.Warn(subject, problem);
        }
    }

    private static bool HasAddress(GitLabWebhook webhook, string url) =>
        Uri.TryCreate(webhook.Url, UriKind.Absolute, out Uri? configured)
        && string.Equals(
            configured.GetLeftPart(UriPartial.Path).TrimEnd('/'),
            url.TrimEnd('/'),
            StringComparison.OrdinalIgnoreCase);

    private string? FindProblem(GitLabWebhook webhook)
    {
        if (!webhook.NoteEvents)
        {
            return "The trigger 'Comments' is off. Turn it on in GitLab.";
        }

        bool isPaused = webhook.DisabledUntil > timeProvider.GetUtcNow();
        bool hasAlert = webhook.AlertStatus is string status && status != WorkingAlertStatus;
        return isPaused || hasAlert
            ? "GitLab stopped its deliveries after failures. Start the reviewer, then send a test request from the webhook's page."
            : null;
    }
}

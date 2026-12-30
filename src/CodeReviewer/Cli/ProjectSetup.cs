using CodeReviewer.Secrets;

namespace CodeReviewer.Cli;

/// <summary>Adds projects and stores their tokens. It asks everything first, so cancelling a question changes nothing.</summary>
internal sealed class ProjectSetup(
    ISettingsStore settingsStore,
    ISecretStore secrets,
    IConsolePrompt prompt,
    ProjectVerifier verifier,
    ISecretRedactor redactor)
{
    private const int MaxProblemLength = 800;

    // Leaves room for the endings of the secret references, which have the same limits.
    private const int MaxAliasLength = 80;

    public async Task<int> AddAsync(string alias, CancellationToken cancellationToken)
    {
        ReviewerSettings settings = settingsStore.Load();
        if (FindAliasProblem(settings, alias) is string aliasProblem)
        {
            Console.Error.WriteLine(aliasProblem);
            return ExitCodes.Problem;
        }

        IReadOnlyList<SettingsProblem> earlier = settingsStore.Validate(settings);
        if (AskProject(settings, alias) is not { } project)
        {
            return ExitCodes.Problem;
        }

        settings.Projects.Add(project);
        List<SettingsProblem> introduced = settingsStore.Validate(settings).Except(earlier).ToList();
        if (introduced.Count > 0)
        {
            foreach (SettingsProblem problem in introduced)
            {
                Console.Error.WriteLine($"{problem.Setting}: {problem.Message}");
            }

            Console.Error.WriteLine("Nothing was saved.");
            return ExitCodes.Problem;
        }

        (string? accessToken, string? webhookToken) = AskTokens(project);
        cancellationToken.ThrowIfCancellationRequested();

        // Settings first: a failure between the two steps leaves a project that asks for its tokens, not lost tokens.
        settingsStore.Save(settings);
        SaveTokens(project, accessToken, webhookToken);
        Console.WriteLine($"Project '{project.Alias}' was added.");
        return await ReportAsync(project, cancellationToken);
    }

    public async Task<int> ConfigureAsync(string alias, CancellationToken cancellationToken)
    {
        ReviewerSettings settings = settingsStore.Load();
        if (ProjectLookup.Find(settings, alias) is not { } project)
        {
            return ExitCodes.Problem;
        }

        bool changed = SetMissingReferences(project);
        (string? accessToken, string? webhookToken) = AskTokens(project);
        cancellationToken.ThrowIfCancellationRequested();
        if (changed)
        {
            settingsStore.Save(settings);
        }

        SaveTokens(project, accessToken, webhookToken);
        Console.WriteLine(accessToken is null && webhookToken is null
            ? "The stored tokens were not changed."
            : $"The entered tokens of project '{project.Alias}' were stored.");
        return await ReportAsync(project, cancellationToken);
    }

    private static string? FindAliasProblem(ReviewerSettings settings, string alias)
    {
        if (alias.Length > MaxAliasLength
            || !alias.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'))
        {
            return $"Use an alias of up to {MaxAliasLength} letters, digits, hyphens, underscores or dots.";
        }

        return settings.Projects.Any(project => ProjectLookup.HasAlias(project, alias))
            ? $"The alias '{alias}' is already used. Run 'projects configure {alias}' to change its tokens."
            : null;
    }

    private ProjectSettings? AskProject(ReviewerSettings settings, string alias)
    {
        string instance = ProjectQuestions.AskInstance(prompt, settings);
        long projectId = ProjectQuestions.AskProjectId(prompt);
        ProjectSettings? existing = settings.Projects.FirstOrDefault(
            candidate => candidate.Instance == instance && candidate.ProjectId == projectId);
        if (existing is not null)
        {
            Console.Error.WriteLine($"Project {projectId} is already configured as '{existing.Alias}'. Nothing was saved.");
            return null;
        }

        ProjectSettings project = new()
        {
            Alias = alias,
            Instance = instance,
            ProjectId = projectId,
            AllowedRequesterIds = ProjectQuestions.AskRequesters(prompt, settings.ProjectDefaults),
            Ci = ProjectQuestions.AskCiPolicy(prompt, settings.ProjectDefaults),
            RouteKey = SharesProjectId(settings, projectId) ? alias : null
        };
        SetMissingReferences(project);
        return project;
    }

    /// <summary>Without its own route, a delivery could not be matched to one of two instances with the same project ID.</summary>
    private static bool SharesProjectId(ReviewerSettings settings, long projectId) =>
        settings.Projects.Any(project => project.ProjectId == projectId && project.RouteKey is null);

    private static bool SetMissingReferences(ProjectSettings project)
    {
        bool changed = false;
        if (string.IsNullOrWhiteSpace(project.AccessTokenRef))
        {
            project.AccessTokenRef = $"{project.Alias}-access-token";
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(project.SigningTokenRef))
        {
            project.SigningTokenRef = $"{project.Alias}-signing-token";
            changed = true;
        }

        return changed;
    }

    private (string? AccessToken, string? WebhookToken) AskTokens(ProjectSettings project)
    {
        string? accessToken = AskToken(
            "Project access token",
            project.AccessTokenRef,
            TokenFormat.FindAccessTokenProblem);
        string? webhookToken = AskToken(
            project.Authentication == WebhookAuthentication.LegacyToken ? "Webhook secret token" : "Webhook signing token",
            project.SigningTokenRef,
            value => TokenFormat.FindWebhookTokenProblem(value, project.Authentication));
        return (accessToken, webhookToken);
    }

    private string? AskToken(string label, string reference, Func<string, string?> findProblem)
    {
        string hint = secrets.Exists(reference) ? "empty keeps the stored one" : "empty skips it for now";
        while (true)
        {
            string? value = prompt.ReadSecret($"{label}, {hint}");
            if (value is null || findProblem(value) is not string problem)
            {
                return value;
            }

            Console.WriteLine(problem);
        }
    }

    private void SaveTokens(ProjectSettings project, string? accessToken, string? webhookToken)
    {
        if (accessToken is not null)
        {
            secrets.Write(project.AccessTokenRef, accessToken);
        }

        if (webhookToken is not null)
        {
            secrets.Write(project.SigningTokenRef, webhookToken);
        }
    }

    /// <summary>Reads the saved settings again and shows whether GitLab accepts the token.</summary>
    private async Task<int> ReportAsync(ProjectSettings project, CancellationToken cancellationToken)
    {
        ReviewerSettings saved = settingsStore.Load();

        // Only this copy is changed, so the tokens of a disabled project can be checked as well.
        foreach (ProjectSettings candidate in saved.Projects.Where(item => ProjectLookup.HasAlias(item, project.Alias)))
        {
            candidate.Enabled = true;
        }

        ProjectKey key = new(project.Instance, project.ProjectId);
        ProjectRuntimeState state = await verifier.VerifyAsync(saved, key, cancellationToken);
        if (state.IsReady)
        {
            string bot = redactor.Summarize($"@{state.Bot?.Username} in {state.PathWithNamespace}");
            Console.WriteLine($"GitLab accepted the access token. Bot: {bot}");
        }
        else
        {
            Console.Error.WriteLine($"The project is not ready. {redactor.Summarize(state.Problem, MaxProblemLength)}");
        }

        WriteWebhook(saved, project);
        Console.WriteLine(ProjectsCommand.RestartNotice);
        return state.IsReady ? ExitCodes.Ok : ExitCodes.Problem;
    }

    private static void WriteWebhook(ReviewerSettings settings, ProjectSettings project)
    {
        string path = WebhookAddress.GetPath(settings, project);
        Console.WriteLine(WebhookAddress.GetUrl(settings, project) is string url
            ? $"Webhook URL: {url}"
            : $"Webhook path: {path}. Run 'tunnel configure' to set the public domain.");
        Console.WriteLine("The GitLab webhook needs this URL, the trigger 'Comments' and the token stored here.");
    }
}

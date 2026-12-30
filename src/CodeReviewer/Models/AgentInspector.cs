using CodeReviewer.Persistence;
using CodeReviewer.Processes;
using CodeReviewer.Secrets;

namespace CodeReviewer.Models;

internal sealed class AgentInspector(
    IEnumerable<IAgentAdapter> adapters,
    IToolLocator tools,
    IProcessRunner processes,
    ISecretRedactor redactor,
    ReviewerSettings settings,
    ILogger<AgentInspector> logger) : IAgentInspector
{
    private const int MaxVersionLength = 60;
    private const string AnyEffort = "high";
    private const string PersonalClaudeProfile = ".claude-personal";
    private const string DefaultCodexProfile = @"%USERPROFILE%\.codex";

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(30);

    private readonly Dictionary<AgentCli, IAgentAdapter> _adapters = adapters.ToDictionary(adapter => adapter.Cli);

    public async Task<IReadOnlyList<AgentCheck>> InspectAsync(CancellationToken cancellationToken)
    {
        // Agents with the same CLI and profile share one inspection.
        Dictionary<(AgentCli Cli, string Profile), Task<AgentCliState>> states = [];
        List<Task<AgentCheck>> checks = [];
        foreach (string key in settings.Models.Agents.Keys.Order(StringComparer.Ordinal))
        {
            if (ResolvedAgent.TryCreate(settings.Models, key, AnyEffort) is not { } agent)
            {
                checks.Add(Task.FromResult(new AgentCheck(key, false, "Model or ProfileDirectory is not set.")));
                continue;
            }

            (AgentCli, string) source = (agent.Settings.Cli, agent.ProfileDirectory.ToUpperInvariant());
            if (!states.TryGetValue(source, out Task<AgentCliState>? state))
            {
                state = InspectCliAsync(_adapters[agent.Settings.Cli], agent.ProfileDirectory, cancellationToken);
                states.Add(source, state);
            }

            checks.Add(CheckAgentAsync(agent, state));
        }

        return await Task.WhenAll(checks);
    }

    public string GetResumeCommand(AgentSession session)
    {
        string directory = $"Set-Location -LiteralPath {Quote(session.WorkingDirectory)}";
        return directory + Environment.NewLine + CreateResumeLine(session);
    }

    private static string CreateResumeLine(AgentSession session)
    {
        string profile = session.Key.ProfileDirectory;
        string id = session.NativeSessionId;
        return session.Cli switch
        {
            AgentCli.Agy => $"agy --resume {id}",
            AgentCli.Claude when IsPersonalClaudeProfile(profile) => $"claude-personal --resume {id}",
            AgentCli.Claude => $"$env:CLAUDE_CONFIG_DIR = {Quote(profile)}; claude --resume {id}",
            AgentCli.Codex when IsDefaultCodexProfile(profile) => $"codex resume {id}",
            AgentCli.Codex => $"$env:CODEX_HOME = {Quote(profile)}; codex resume {id}",
            _ => throw new InvalidOperationException($"Unknown CLI '{session.Cli}'.")
        };
    }

    private static bool IsPersonalClaudeProfile(string profile) =>
        Path.GetFileName(profile).Equals(PersonalClaudeProfile, StringComparison.OrdinalIgnoreCase);

    private static bool IsDefaultCodexProfile(string profile) =>
        ResolvedAgent.ExpandDirectory(DefaultCodexProfile).Equals(profile, StringComparison.OrdinalIgnoreCase);

    /// <summary>PowerShell ends a single-quoted string at typographic quotes too, so all of them are doubled.</summary>
    private static string Quote(string value)
    {
        IEnumerable<string> characters = value.Select(character =>
            character is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B'
                ? new string(character, 2)
                : character.ToString());
        return $"'{string.Concat(characters)}'";
    }

    private async Task<AgentCliState> InspectCliAsync(
        IAgentAdapter adapter,
        string profileDirectory,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(profileDirectory))
        {
            return new AgentCliState(false, "The profile directory does not exist. Check the ProfileDirectory setting.");
        }

        if (adapter.FindProfileProblem(profileDirectory) is { } problem)
        {
            return new AgentCliState(false, problem);
        }

        try
        {
            return await InspectToolAsync(adapter, profileDirectory, cancellationToken);
        }
        catch (ToolUnavailableException exception)
        {
            logger.LogDebug(exception, "The {Tool} CLI is unavailable.", adapter.ToolName);
            return new AgentCliState(
                false,
                $"{adapter.ToolName} was not found or cannot start. Install it or set Executables:{adapter.ToolName}.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "The check of the {Tool} CLI failed.", adapter.ToolName);
            return new AgentCliState(false, $"The check of {adapter.ToolName} failed. See the local log.");
        }
    }

    private async Task<AgentCliState> InspectToolAsync(
        IAgentAdapter adapter,
        string profileDirectory,
        CancellationToken cancellationToken)
    {
        ResolvedTool tool = tools.Locate(adapter.ToolName);
        ProcessResult versionResult = await RunAsync(adapter, tool, ["--version"], profileDirectory, cancellationToken);
        if (!versionResult.Succeeded)
        {
            return new AgentCliState(false, $"{adapter.ToolName} did not report its version.");
        }

        string version = $"{adapter.ToolName} {DescribeVersion(versionResult.StandardOutput)}";
        ProcessResult signIn = await RunAsync(adapter, tool, adapter.SignInArguments, profileDirectory, cancellationToken);
        if (signIn.TimedOut)
        {
            return new AgentCliState(false, $"{version}: the sign-in check did not finish in time.");
        }

        if (!adapter.IsSignedIn(signIn))
        {
            return new AgentCliState(false, $"{version}: signed out. Open the CLI with this profile and sign in.");
        }

        IReadOnlyList<AgentModelInfo>? models = await ListModelsAsync(adapter, tool, profileDirectory, cancellationToken);
        return new AgentCliState(true, $"{version}, signed in.", models);
    }

    private async Task<IReadOnlyList<AgentModelInfo>?> ListModelsAsync(
        IAgentAdapter adapter,
        ResolvedTool tool,
        string profileDirectory,
        CancellationToken cancellationToken)
    {
        if (adapter.ModelListArguments is not { } arguments)
        {
            return null;
        }

        ProcessResult result = await RunAsync(adapter, tool, arguments, profileDirectory, cancellationToken);
        return result.Succeeded ? adapter.ReadModels(result.StandardOutput) : null;
    }

    private Task<ProcessResult> RunAsync(
        IAgentAdapter adapter,
        ResolvedTool tool,
        IReadOnlyList<string> arguments,
        string profileDirectory,
        CancellationToken cancellationToken)
    {
        ProcessRequest request = new()
        {
            FileName = tool.FileName,
            Arguments = [.. tool.PrefixArguments, .. arguments],

            // A fixed directory without agent configuration, independent of where doctor was started.
            WorkingDirectory = Environment.SystemDirectory,
            Environment = adapter.CreateEnvironment(profileDirectory),
            Timeout = CommandTimeout
        };
        return processes.RunAsync(request, cancellationToken);
    }

    /// <summary>Returns the version number from output such as <c>2.0.1 (Name)</c> or <c>name-cli 2.0.1</c>.</summary>
    private string DescribeVersion(string output)
    {
        string? version = output
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(word => char.IsAsciiDigit(word[0]));
        return version is null ? "(unknown version)" : redactor.Summarize(version, MaxVersionLength);
    }

    private async Task<AgentCheck> CheckAgentAsync(ResolvedAgent agent, Task<AgentCliState> pendingState)
    {
        AgentCliState state = await pendingState;
        if (!state.Ready)
        {
            return new AgentCheck(agent.Key, false, state.Detail);
        }

        (bool available, string detail) = CheckModels(GetUses(agent.Key), state.Models);
        return new AgentCheck(agent.Key, available, $"{state.Detail} {detail}");
    }

    /// <summary>Resolves the agent once for each effort that its roles request.</summary>
    private List<ResolvedAgent> GetUses(string key)
    {
        ModelSettings models = settings.Models;
        return models.Dispatchers
            .Concat(models.Reviewers)
            .Concat(models.Verifiers)
            .Concat(models.FinalCheckers)
            .Where(assignment => assignment.Agent == key)
            .SelectMany(assignment => new[] { assignment.GeneralEffort, assignment.InDepthEffort })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(effort => ResolvedAgent.TryCreate(models, key, effort))
            .OfType<ResolvedAgent>()
            .ToList();
    }

    private static (bool Available, string Detail) CheckModels(
        List<ResolvedAgent> uses,
        IReadOnlyList<AgentModelInfo>? models)
    {
        if (uses.Count == 0)
        {
            return (true, "No role uses this agent.");
        }

        string names = string.Join(", ", uses.Select(use => $"{use.Model} with effort {use.Effort}"));
        if (models is null)
        {
            return (true, $"Not listed by the CLI, so the first turn confirms: {names}.");
        }

        List<string> problems = uses.Select(use => FindModelProblem(use, models)).OfType<string>().Distinct().ToList();
        return problems.Count > 0
            ? (false, string.Join(' ', problems))
            : (true, $"Available: {names}.{DescribeWindowLimit(uses[0], models)}");
    }

    private static string? FindModelProblem(ResolvedAgent use, IReadOnlyList<AgentModelInfo> models)
    {
        if (FindModel(use, models) is not { } model)
        {
            return $"The CLI does not list the model {use.Model}.";
        }

        return model.Efforts?.Contains(use.Effort, StringComparer.OrdinalIgnoreCase) == false
            ? $"{use.Model} does not offer the effort {use.Effort}."
            : null;
    }

    private static string DescribeWindowLimit(ResolvedAgent use, IReadOnlyList<AgentModelInfo> models)
    {
        long? requested = use.Settings.ContextWindow;
        long? maximum = FindModel(use, models)?.MaxContextWindow;
        return requested > maximum
            ? $" The CLI limits the context window to {maximum} tokens instead of the configured {requested}."
            : string.Empty;
    }

    private static AgentModelInfo? FindModel(ResolvedAgent use, IReadOnlyList<AgentModelInfo> models) =>
        models.FirstOrDefault(model => model.Id.Equals(use.Model, StringComparison.OrdinalIgnoreCase));
}

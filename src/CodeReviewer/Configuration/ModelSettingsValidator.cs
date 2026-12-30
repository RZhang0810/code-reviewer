using CodeReviewer.Models;

namespace CodeReviewer.Configuration;

/// <summary>Checks agents and the roles they are assigned to.</summary>
internal sealed class ModelSettingsValidator(ModelSettings models)
{
    private const int RequiredReviewers = 3;
    private const int MinimumVerifiers = 2;

    private readonly List<SettingsProblem> _problems = [];

    public IReadOnlyList<SettingsProblem> Validate()
    {
        foreach ((string key, AgentSettings agent) in models.Agents)
        {
            ValidateAgent(key, agent);
        }

        ValidateAssignments("models.dispatchers", models.Dispatchers);
        ValidateAssignments("models.reviewers", models.Reviewers);
        ValidateAssignments("models.verifiers", models.Verifiers);
        ValidateAssignments("models.finalCheckers", models.FinalCheckers);

        if (models.Dispatchers.Count == 0)
        {
            Add("models.dispatchers", "Assign at least one agent to interpret ambiguous requests.");
        }

        if (models.Reviewers.Count != RequiredReviewers)
        {
            Add("models.reviewers", $"Assign exactly {RequiredReviewers} independent reviewers.");
        }

        if (models.Verifiers.Count < MinimumVerifiers)
        {
            Add("models.verifiers", $"Assign at least {MinimumVerifiers} agents, because the primary verifier alternates.");
        }

        if (models.FinalCheckers.Count == 0)
        {
            Add("models.finalCheckers", "Assign at least one agent for the final check before a merge.");
        }

        return _problems;
    }

    private void ValidateAgent(string key, AgentSettings agent)
    {
        string setting = $"models.agents.{key}";
        if (!SafeName.IsValid(key))
        {
            Add(setting, $"The agent key is not valid. {SafeName.Rule}");
        }

        if (!Enum.IsDefined(agent.Cli))
        {
            Add($"{setting}.cli", $"Use one of: {string.Join(", ", Enum.GetNames<AgentCli>())}.");
        }

        CheckText($"{setting}.displayName", agent.DisplayName, "Set the name shown in reviews.");
        CheckText($"{setting}.model", agent.Model, "Set the model ID.");
        if (agent.ModelTemplate is string template && !IsUsableTemplate(template))
        {
            Add($"{setting}.modelTemplate", "Use only the placeholders {model} and {effort}, or remove the setting.");
        }

        if (agent.EffortMap.Any(entry => string.IsNullOrWhiteSpace(entry.Key) || string.IsNullOrWhiteSpace(entry.Value)))
        {
            Add($"{setting}.effortMap", "Every entry needs an effort name and a value.");
        }

        if (agent.ContextWindow is <= 0)
        {
            Add($"{setting}.contextWindow", "Use a positive number of tokens, or remove the setting to use the CLI's default.");
        }

        if (!SettingsValidator.IsAbsolutePath(agent.ProfileDirectory))
        {
            Add($"{setting}.profileDirectory", "Use the absolute path of the CLI profile. Environment variables are allowed.");
        }
    }

    private void ValidateAssignments(string setting, List<AgentAssignment> assignments)
    {
        for (int index = 0; index < assignments.Count; index++)
        {
            AgentAssignment assignment = assignments[index];
            string entry = $"{setting}[{index}]";
            if (!models.Agents.ContainsKey(assignment.Agent))
            {
                Add($"{entry}.agent", $"The agent '{assignment.Agent}' is not defined in models.agents.");
            }

            CheckText($"{entry}.generalEffort", assignment.GeneralEffort, "Set an effort name.");
            CheckText($"{entry}.inDepthEffort", assignment.InDepthEffort, "Set an effort name.");
        }

        if (assignments.DistinctBy(assignment => assignment.Agent, StringComparer.Ordinal).Count() != assignments.Count)
        {
            Add(setting, "The same agent is assigned more than once. Assigned agents must be independent.");
        }
    }

    private static bool IsUsableTemplate(string template)
    {
        string rest = template
            .Replace("{model}", string.Empty, StringComparison.Ordinal)
            .Replace("{effort}", string.Empty, StringComparison.Ordinal);
        return !string.IsNullOrWhiteSpace(template) && !rest.AsSpan().ContainsAny('{', '}');
    }

    private void CheckText(string setting, string value, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Add(setting, message);
        }
    }

    private void Add(string setting, string message) => _problems.Add(new SettingsProblem(setting, message));
}

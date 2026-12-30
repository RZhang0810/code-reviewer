namespace CodeReviewer.Models;

/// <summary>A configured agent with the exact model and effort names its CLI receives.</summary>
internal sealed record ResolvedAgent(
    string Key,
    AgentSettings Settings,
    string ProfileDirectory,
    string Model,
    string Effort)
{
    private const string ModelPlaceholder = "{model}";
    private const string EffortPlaceholder = "{effort}";

    /// <summary>True when the model name includes the effort, so a confirmed model also confirms the effort.</summary>
    public bool ModelNamesEffort =>
        Settings.ModelTemplate?.Contains(EffortPlaceholder, StringComparison.Ordinal) == true;

    /// <summary>Returns null when the agent has no usable model or profile setting.</summary>
    public static ResolvedAgent? TryCreate(ModelSettings models, string key, string requestedEffort)
    {
        if (!models.Agents.TryGetValue(key, out AgentSettings? settings)
            || string.IsNullOrWhiteSpace(settings.Model)
            || string.IsNullOrWhiteSpace(settings.ProfileDirectory))
        {
            return null;
        }

        string effort = settings.EffortMap.GetValueOrDefault(requestedEffort, requestedEffort);
        return new ResolvedAgent(
            key,
            settings,
            ExpandDirectory(settings.ProfileDirectory),
            ApplyTemplate(settings, effort),
            effort);
    }

    public static string ExpandDirectory(string directory)
    {
        string expanded = Path.GetFullPath(Environment.ExpandEnvironmentVariables(directory));
        return Path.TrimEndingDirectorySeparator(expanded);
    }

    private static string ApplyTemplate(AgentSettings settings, string effort)
    {
        if (string.IsNullOrWhiteSpace(settings.ModelTemplate))
        {
            return settings.Model;
        }

        return settings.ModelTemplate
            .Replace(ModelPlaceholder, settings.Model, StringComparison.Ordinal)
            .Replace(EffortPlaceholder, effort, StringComparison.Ordinal);
    }
}

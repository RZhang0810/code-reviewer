using CodeReviewer.Models;

namespace CodeReviewer.Review;

/// <summary>Sends turns to configured agents with the effort and time limit that belong to the review depth.</summary>
internal sealed class AgentTurns(IAgentRunner runner, ReviewerSettings settings, ILogger<AgentTurns> logger)
{
    public async Task<AgentTurnResult> RunAsync(
        ReviewContext context,
        AgentAssignment assignment,
        AgentRole role,
        string prompt,
        string schema,
        CancellationToken cancellationToken,
        bool isSecondOpinion = false)
    {
        bool inDepth = context.Depth == ReviewDepth.InDepth;
        int minutes = inDepth ? settings.Limits.InDepthTurnMinutes : settings.Limits.GeneralTurnMinutes;
        AgentTurnRequest request = new()
        {
            MergeRequest = context.MergeRequest,
            JobId = context.Job.Id,
            AgentKey = assignment.Agent,
            Role = role,
            IsSecondOpinion = isSecondOpinion,
            Effort = inDepth ? assignment.InDepthEffort : assignment.GeneralEffort,
            Prompt = prompt,
            JsonSchema = schema,
            Timeout = TimeSpan.FromMinutes(minutes),
            Deadline = context.Deadline
        };
        AgentTurnResult result = await runner.RunAsync(request, cancellationToken);
        Log(context, request, result);
        return result;
    }

    public string GetDisplayName(string agentKey) =>
        settings.Models.Agents.TryGetValue(agentKey, out AgentSettings? agent) && !string.IsNullOrWhiteSpace(agent.DisplayName)
            ? agent.DisplayName
            : agentKey;

    /// <summary>Names the primary verifier and documents when it replaced the assigned one.</summary>
    public string DescribePrimary(VerifierRoster roster, string primaryKey) => roster.IsReplacement(primaryKey)
        ? $"{GetDisplayName(primaryKey)}, replacing {GetDisplayName(roster.AssignedKey)}, which was not available"
        : GetDisplayName(primaryKey);

    /// <summary>A short publishable description. The detailed problem stays in the local log.</summary>
    public static string Describe(AgentTurnStatus status) => status switch
    {
        AgentTurnStatus.Succeeded or AgentTurnStatus.InvalidOutput => "it returned no valid answer",
        AgentTurnStatus.TimedOut => "it reached its time limit",
        AgentTurnStatus.Unavailable => "it was not available",
        AgentTurnStatus.ProviderFailure => "its provider reported a failure or limit",
        AgentTurnStatus.SessionFailure => "its saved conversation could not be continued",
        _ => "it failed"
    };

    /// <summary>True when the same turn may work in a later attempt without a local fix.</summary>
    public static bool MayRecover(AgentTurnStatus status) =>
        status is not (AgentTurnStatus.Unavailable or AgentTurnStatus.SessionFailure);

    private void Log(ReviewContext context, AgentTurnRequest request, AgentTurnResult result)
    {
        LogLevel level = result.Succeeded ? LogLevel.Information : LogLevel.Warning;
        logger.Log(
            level,
            result.Succeeded ? default : LogEvents.AgentTurnFailed,
            "{Project} !{Iid}: {Agent} finished a {Role} turn with {Status} after {Duration:hh\\:mm\\:ss}. {Problem}",
            context.Project.Alias,
            context.MergeRequest.Iid,
            request.AgentKey,
            request.Role,
            result.Status,
            result.Duration,
            result.Problem ?? string.Empty);
    }
}

using System.Text.Json;
using CodeReviewer.Models;
using CodeReviewer.Secrets;

namespace CodeReviewer.Commands;

/// <summary>Asks the configured dispatcher models in order and returns the first answer that passes validation.</summary>
internal sealed class DispatcherClient(
    ReviewerSettings settings,
    IAgentRunner agents,
    ISecretRedactor redactor,
    TimeProvider time,
    ILogger<DispatcherClient> logger)
{
    /// <summary>
    /// Returns null when no dispatcher gave a usable answer. <paramref name="read"/> validates the model's JSON and
    /// returns null, or throws <see cref="JsonException"/>, for an answer that breaks the contract.
    /// </summary>
    public async Task<T?> AskAsync<T>(
        MergeRequestKey mergeRequest,
        string prompt,
        string schema,
        Func<string, T?> read,
        CancellationToken cancellationToken)
        where T : class
    {
        foreach (AgentAssignment dispatcher in settings.Models.Dispatchers)
        {
            AgentTurnRequest request = CreateRequest(mergeRequest, dispatcher, prompt, schema);
            AgentTurnResult result = await agents.RunAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                logger.LogWarning(
                    "{MergeRequest}: dispatcher {Agent} did not answer ({Status}): {Problem}",
                    mergeRequest,
                    dispatcher.Agent,
                    result.Status,
                    redactor.Summarize(result.Problem));
                continue;
            }

            if (TryRead(result.Json, read) is T answer)
            {
                return answer;
            }

            logger.LogWarning(
                "{MergeRequest}: dispatcher {Agent} returned an answer that does not follow the contract.",
                mergeRequest,
                dispatcher.Agent);
        }

        return null;
    }

    public static T? TryRead<T>(string? json, Func<string, T?> read)
        where T : class
    {
        try
        {
            return json is null ? null : read(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private AgentTurnRequest CreateRequest(
        MergeRequestKey mergeRequest,
        AgentAssignment dispatcher,
        string prompt,
        string schema)
    {
        // A reserved slot still leaves a possible queue of dispatchers. With one process all roles share it.
        TimeSpan timeout = TimeSpan.FromMinutes(settings.Limits.DispatchTurnMinutes);
        TimeSpan longestWait = TimeSpan.FromMinutes(settings.Limits.GeneralTurnMinutes);
        return new AgentTurnRequest
        {
            MergeRequest = mergeRequest,
            AgentKey = dispatcher.Agent,
            Role = AgentRole.Dispatcher,
            Effort = dispatcher.GeneralEffort,
            Prompt = prompt,
            JsonSchema = schema,
            Timeout = timeout,
            Deadline = time.GetUtcNow() + longestWait + timeout
        };
    }
}

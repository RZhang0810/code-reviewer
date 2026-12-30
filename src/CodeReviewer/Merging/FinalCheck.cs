using CodeReviewer.Commands;
using CodeReviewer.Models;
using CodeReviewer.Publication;
using CodeReviewer.Review;
using CodeReviewer.Secrets;

namespace CodeReviewer.Merging;

/// <summary>
/// Asks an agent in a completely new session whether anything on the merge request itself speaks against merging now.
/// The agent gets no code. Its answer can stop a merge but never allow one that the fixed checks refuse.
/// </summary>
internal sealed class FinalCheck(
    ReviewerSettings settings,
    IAgentRunner agents,
    ISecretRedactor redactor,
    TimeProvider time,
    ILogger<FinalCheck> logger)
{
    private const int MaxTextLength = 200_000;

    /// <summary>Returns null when no agent gave a usable answer, which never counts as clear.</summary>
    public async Task<(FinalCheckAnswer Answer, string Agent)?> RunAsync(
        MergeRequestKey key,
        MergeRequestFacts facts,
        MergeSubject subject,
        CancellationToken cancellationToken)
    {
        string prompt = new CommandPrompt(redactor)
            .AddFact("today", time.GetLocalNow().ToString("dddd, yyyy-MM-dd HH:mm zzz", System.Globalization.CultureInfo.InvariantCulture))
            .AddData("facts", subject.Facts, MaxTextLength)
            .AddData("title", facts.MergeRequest.Title, MaxTextLength)
            .AddData("description", facts.MergeRequest.Description, MaxTextLength)
            .AddData("comments", subject.Comments, MaxTextLength)
            .Render("final-check.md");
        foreach (AgentAssignment assignment in settings.Models.FinalCheckers)
        {
            AgentTurnResult result = await agents.RunAsync(CreateRequest(key, assignment, prompt), cancellationToken);
            if (result.Succeeded && DispatcherClient.TryRead(result.Json, FinalCheckAnswer.Read) is { } answer)
            {
                return (answer, assignment.Agent);
            }

            logger.LogWarning(
                "{MergeRequest}: {Agent} gave no usable answer to the final check ({Status}): {Problem}",
                key,
                assignment.Agent,
                result.Status,
                redactor.Summarize(result.Problem ?? "The answer does not follow the contract."));
        }

        return null;
    }

    private AgentTurnRequest CreateRequest(MergeRequestKey key, AgentAssignment assignment, string prompt)
    {
        TimeSpan timeout = TimeSpan.FromMinutes(settings.Limits.DispatchTurnMinutes);
        TimeSpan longestWait = TimeSpan.FromMinutes(settings.Limits.GeneralTurnMinutes);
        return new AgentTurnRequest
        {
            MergeRequest = key,
            AgentKey = assignment.Agent,
            Role = AgentRole.FinalCheck,
            NewSession = true,
            Effort = assignment.GeneralEffort,
            Prompt = prompt,
            JsonSchema = PromptLibrary.Read("Schemas.final-check.json"),
            Timeout = timeout,
            Deadline = time.GetUtcNow() + longestWait + timeout
        };
    }
}

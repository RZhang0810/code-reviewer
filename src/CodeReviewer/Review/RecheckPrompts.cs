namespace CodeReviewer.Review;

/// <summary>Builds the prompts of one recheck conversation. Contributors and earlier verifiers are left out.</summary>
internal sealed class RecheckPrompts(ReviewContext context)
{
    public string CreateInitial(IReadOnlyList<Finding> issues)
    {
        PromptComposer composer = new();
        PromptParts.AddEvidence(composer, context);
        composer.AddData("issues", PromptParts.ToJson(issues.Select(Describe)));
        Dictionary<string, string> values = PromptParts.CreateValues(context);
        PromptParts.AddGroundRules(composer, values);
        return composer.Render("recheck.md", values);
    }

    public string CreateCorrection(IReadOnlyList<string> problems, IReadOnlyList<Finding> undecided)
    {
        PromptComposer composer = new();
        composer.AddData("problems", PromptParts.ToJson(problems));
        composer.AddData("issues-to-decide", PromptParts.ToJson(undecided.Select(Describe)));
        return composer.Render("recheck-correction.md", PromptParts.CreateValues(context));
    }

    private static object Describe(Finding issue) => new
    {
        issue.IssueId,
        issue.Status,
        issue.Priority,
        issue.Category,
        Path = issue.Location.Path,
        issue.Location.Side,
        issue.Location.StartLine,
        issue.Location.EndLine,
        issue.Symbol,
        issue.Title,
        issue.RootCause,
        issue.Scenario,
        ExpectedBehavior = issue.Expected,
        ActualBehavior = issue.Actual,
        issue.Impact,
        issue.Evidence,
        issue.SuggestedFix,
        issue.LastSeenHeadSha,
        issue.DiscussionId
    };
}

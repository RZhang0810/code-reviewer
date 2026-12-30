using System.Globalization;

namespace CodeReviewer.Review;

/// <summary>Builds the prompts of one reviewer conversation.</summary>
internal sealed class ReviewerPrompts(ReviewContext context, DiagnosticsReport? diagnostics)
{
    public string CreateInitial()
    {
        PromptComposer composer = new();
        PromptParts.AddFocus(composer, context);
        PromptParts.AddEvidence(composer, context);
        composer.AddData("eligible-files", PromptParts.ToJson(context.Evidence.EligiblePaths));
        composer.AddData("excluded-files", PromptParts.ToJson(context.Evidence.Excluded));
        PromptParts.AddDiagnostics(composer, diagnostics);

        Dictionary<string, string> values = CreateValues();
        PromptParts.AddGroundRules(composer, values);
        values["scopeRules"] = composer.Render(GetScopeTemplate(), values);
        values["areas"] = PromptLibrary.Read("reviewer-areas.md").Trim();
        values["depthRules"] = composer.Render(
            context.Depth == ReviewDepth.InDepth ? "reviewer-in-depth.md" : "reviewer-general.md",
            values);
        return composer.Render("reviewer.md", values);
    }

    public string CreateCorrection(ReviewerAssessment assessment)
    {
        PromptComposer composer = new();
        PromptParts.AddFocus(composer, context);
        composer.AddData("problems", PromptParts.ToJson(assessment.FindProblems()));
        composer.AddData("accepted-candidates", PromptParts.ToJson(DescribeAccepted(assessment)));
        composer.AddData("files-to-account-for", PromptParts.ToJson(assessment.CoverageGaps.Select(file => file.Path)));
        return composer.Render("reviewer-correction.md", CreateValues());
    }

    public string CreateContinuation(ReviewerAssessment assessment, int batch, int maxBatches)
    {
        PromptComposer composer = new();
        PromptParts.AddFocus(composer, context);
        composer.AddData("accepted-candidates", PromptParts.ToJson(DescribeAccepted(assessment)));
        if (assessment.Rejected.Count > 0)
        {
            composer.AddData("returned-candidates", PromptParts.ToJson(assessment.Rejected));
        }

        Dictionary<string, string> values = CreateValues();
        values["batch"] = batch.ToString(CultureInfo.InvariantCulture);
        values["maxBatches"] = maxBatches.ToString(CultureInfo.InvariantCulture);
        return composer.Render("reviewer-continuation.md", values);
    }

    private Dictionary<string, string> CreateValues()
    {
        Dictionary<string, string> values = PromptParts.CreateValues(context);
        values["maxCandidates"] = ReviewerAssessment.MaxCandidatesPerResponse.ToString(CultureInfo.InvariantCulture);
        return values;
    }

    private string GetScopeTemplate() => context.Scope switch
    {
        ReviewScopeKind.Focused => "reviewer-scope-focused.md",
        ReviewScopeKind.Incremental => "reviewer-scope-incremental.md",
        _ => "reviewer-scope-full.md"
    };

    private static object DescribeAccepted(ReviewerAssessment assessment) =>
        assessment.Accepted.Select(candidate => new { LocalId = candidate.CandidateId, candidate.Title });
}

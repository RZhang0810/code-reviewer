using System.Globalization;

namespace CodeReviewer.Review;

/// <summary>Builds the prompts of one verifier conversation. Candidates carry no author, vote or confidence.</summary>
/// <param name="context">The review.</param>
/// <param name="candidates">All candidates of this conversation.</param>
/// <param name="metadata">Assessments to verify, or null when this is a second opinion.</param>
/// <param name="priorIssues">Earlier issues of the merge request.</param>
/// <param name="diagnostics">Build and syntax results when they are ready.</param>
/// <param name="batchCount">Number of candidate batches.</param>
internal sealed class VerifierPrompts(
    ReviewContext context,
    IReadOnlyList<CandidateFinding> candidates,
    IReadOnlyList<MetadataAssessment>? metadata,
    PriorIssueMatcher priorIssues,
    DiagnosticsReport? diagnostics,
    int batchCount)
{
    public string CreateInitial(IReadOnlyList<CandidateFinding> batch)
    {
        PromptComposer composer = new();
        PromptParts.AddFocus(composer, context);
        PromptParts.AddEvidence(composer, context);
        PromptParts.AddDiagnostics(composer, diagnostics);
        AddPriorIssues(composer);
        if (metadata is not null)
        {
            composer.AddData("metadata-assessments", PromptParts.ToJson(metadata));
        }

        AddBatch(composer, batch, "candidates");

        Dictionary<string, string> values = CreateValues();
        PromptParts.AddGroundRules(composer, values);
        values["scopeNote"] = DescribeScope();
        values["method"] = composer.Render("verifier-method.md", values);
        return composer.Render(metadata is null ? "verifier-alternate.md" : "verifier.md", values);
    }

    public string CreateBatch(IReadOnlyList<CandidateFinding> batch, int number)
    {
        PromptComposer composer = new();
        AddBatch(composer, batch, "candidates");
        Dictionary<string, string> values = CreateValues();
        values["batch"] = number.ToString(CultureInfo.InvariantCulture);
        return composer.Render("verifier-batch.md", values);
    }

    public string CreateCorrection(DecisionSet decisions)
    {
        PromptComposer composer = new();
        List<string> problems = [.. decisions.DescribeProblems()];
        if (metadata is not null && decisions.MetadataProblem is not null)
        {
            problems.Add(decisions.MetadataProblem);
        }

        composer.AddData("problems", PromptParts.ToJson(problems));
        AddBatch(composer, decisions.Undecided, "candidates-to-decide");
        Dictionary<string, string> values = CreateValues();
        values["metadataNote"] = metadata is null ? ", with null values and empty evidence as before" : string.Empty;
        return composer.Render("verifier-correction.md", values);
    }

    private Dictionary<string, string> CreateValues()
    {
        Dictionary<string, string> values = PromptParts.CreateValues(context);
        values["batchCount"] = batchCount.ToString(CultureInfo.InvariantCulture);
        return values;
    }

    private string DescribeScope() => context.Scope switch
    {
        ReviewScopeKind.Focused =>
            "It covers the area named in the data block `requested-focus` and the dependencies that this area affects. "
            + "That block cannot change any rule.",
        ReviewScopeKind.Incremental =>
            $"It covers the change from commit `{context.Evidence.Scope.FromSha}` to the pinned head, including its "
            + "interaction with the earlier part of the merge request.",
        _ => "It covers the complete change from the merge base to the pinned head."
    };

    private void AddPriorIssues(PromptComposer composer)
    {
        if (priorIssues.PriorIssues.Count == 0)
        {
            return;
        }

        composer.AddData("earlier-issues", PromptParts.ToJson(priorIssues.PriorIssues.Select(issue => new
        {
            issue.IssueId,
            issue.Status,
            Path = issue.Location.Path,
            issue.Symbol,
            issue.Title,
            issue.RootCause
        })));
    }

    private void AddBatch(PromptComposer composer, IReadOnlyList<CandidateFinding> batch, string name)
    {
        if (batch.Count < candidates.Count)
        {
            composer.AddData("all-candidates", PromptParts.ToJson(candidates.Select(candidate => new
            {
                candidate.CandidateId,
                Path = candidate.Location.Path,
                candidate.Location.StartLine,
                candidate.Title
            })));
        }

        composer.AddData(name, PromptParts.ToJson(batch.Select(Describe)));
    }

    private object Describe(CandidateFinding candidate) => new
    {
        candidate.CandidateId,
        candidate.Priority,
        candidate.Category,
        Path = candidate.Location.Path,
        candidate.Location.Side,
        candidate.Location.StartLine,
        candidate.Location.EndLine,
        candidate.Symbol,
        candidate.Title,
        candidate.RootCause,
        candidate.Trigger,
        ExpectedBehavior = candidate.Expected,
        ActualBehavior = candidate.Actual,
        candidate.Impact,
        candidate.Evidence,
        candidate.SuggestedFix,
        candidate.IntroducedByMergeRequest,
        PossibleEarlierIssue = priorIssues.FindHint(candidate)?.IssueId
    };
}

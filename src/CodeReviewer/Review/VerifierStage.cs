using CodeReviewer.Models;
using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <summary>
/// Has the primary verifier decide every candidate and the alternate verifier assess the critical ones independently.
/// Finished decisions are saved, so a restart does not repeat them.
/// </summary>
internal sealed class VerifierStage(
    AgentTurns turns,
    IJobStore jobs,
    IReviewStore reviews,
    ReviewerSettings settings,
    ILogger<VerifierStage> logger)
{
    private const int CandidatesPerTurn = 15;

    public async Task<VerificationResult> RunAsync(
        ReviewContext context,
        ReviewerResults reviewers,
        DiagnosticsReport? diagnostics,
        CancellationToken cancellationToken)
    {
        if (!NeedsVerifier(reviewers))
        {
            return CreateUnneeded(reviewers);
        }

        List<AgentAssignment> verifiers = settings.Models.Verifiers.DistinctBy(verifier => verifier.Agent).ToList();
        if (verifiers.Count == 0)
        {
            return CreateWithheld(reviewers, "No verifier is configured.");
        }

        IReadOnlyList<VerificationRecord> saved = await reviews.ListVerificationsAsync(context.Job.Id, cancellationToken);
        PriorIssueMatcher priorIssues = new(
            await reviews.ListFindingsAsync(context.MergeRequest, cancellationToken),
            context.Paths);
        string assigned = await jobs.AssignPrimaryVerifierAsync(
            context.Job.Id,
            context.LeaseOwner,
            verifiers.Select(verifier => verifier.Agent).ToList(),
            cancellationToken);
        VerifierRoster roster = new(verifiers, assigned);

        VerificationRecord? primary = saved.FirstOrDefault(record => !record.IsAlternate);
        if (primary is null)
        {
            (primary, string problem) = await RunPrimaryAsync(
                context,
                roster,
                reviewers,
                priorIssues,
                diagnostics,
                cancellationToken);
            if (primary is null)
            {
                return CreateWithheld(reviewers, problem);
            }
        }

        Dictionary<string, CandidateVerdict> verdicts = CompleteVerdicts(context, reviewers, primary, out List<string> undecided);
        SecondOpinions second = await GetSecondOpinionsAsync(
            context,
            roster,
            reviewers,
            priorIssues,
            diagnostics,
            primary,
            saved.FirstOrDefault(record => record.IsAlternate),
            verdicts,
            cancellationToken);
        return Settle(context, reviewers, roster, primary, second, verdicts, undecided);
    }

    /// <summary>The model is skipped only when there is nothing at all to verify.</summary>
    public static bool NeedsVerifier(ReviewerResults reviewers)
    {
        List<MetadataAssessment> metadata = reviewers.Usable
            .Select(record => record.Metadata)
            .Where(assessment => assessment != MetadataAssessment.NotVerified)
            .ToList();
        bool metadataAgreed = metadata.Count > 0
            && metadata.TrueForAll(assessment => assessment is
            {
                TitleAccurate: true,
                DescriptionAccurate: true,
                ProposedTitle: null,
                ProposedDescription: null
            });
        return reviewers.Candidates.Count > 0 || !metadataAgreed;
    }

    private static VerificationResult CreateUnneeded(ReviewerResults reviewers)
    {
        string evidence = reviewers.Usable
            .Select(record => record.Metadata.Evidence)
            .FirstOrDefault(evidence => evidence.Length > 0, string.Empty);
        return new VerificationResult
        {
            Outcome = new VerificationOutcome { Completed = true, Counts = new Dictionary<FindingDisposition, int>() },
            Verdicts = new Dictionary<string, CandidateVerdict>(),
            Metadata = new MetadataAssessment(true, true, evidence, null, null),
            ConfirmedTwice = new HashSet<string>()
        };
    }

    private static VerificationResult CreateWithheld(ReviewerResults reviewers, string reason) => new()
    {
        Outcome = new VerificationOutcome
        {
            Completed = false,
            FailureReason = reason,
            Counts = new Dictionary<FindingDisposition, int>()
        },
        Verdicts = new Dictionary<string, CandidateVerdict>(),
        Metadata = MetadataAssessment.NotVerified,
        ConfirmedTwice = new HashSet<string>(),
        WithheldCandidates = reviewers.Candidates.Count
    };

    private async Task<(VerificationRecord? Record, string Problem)> RunPrimaryAsync(
        ReviewContext context,
        VerifierRoster roster,
        ReviewerResults reviewers,
        PriorIssueMatcher priorIssues,
        DiagnosticsReport? diagnostics,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<MetadataAssessment> metadata = AnonymizeMetadata(reviewers);
        List<string> problems = [];
        foreach (AgentAssignment verifier in roster.InOrder)
        {
            (VerificationRecord? record, AgentTurnStatus status) = await VerifyAsync(
                context,
                verifier,
                reviewers.Candidates,
                metadata,
                priorIssues,
                diagnostics,
                cancellationToken);
            if (record is not null)
            {
                return (record, string.Empty);
            }

            problems.Add($"{turns.GetDisplayName(verifier.Agent)}: {AgentTurns.Describe(status)}");
            logger.LogWarning(
                "{Project} !{Iid}: verifier {Agent} could not verify the findings.",
                context.Project.Alias,
                context.MergeRequest.Iid,
                verifier.Agent);
        }

        return (null, $"No verifier could check the findings. {string.Join("; ", problems)}.");
    }

    /// <summary>Distinct assessments in an order that depends only on their text.</summary>
    private static List<MetadataAssessment> AnonymizeMetadata(ReviewerResults reviewers) => reviewers.Usable
        .Select(record => record.Metadata)
        .Where(assessment => assessment != MetadataAssessment.NotVerified)
        .Distinct()
        .OrderBy(assessment => assessment.Evidence, StringComparer.Ordinal)
        .ToList();

    private async Task<(VerificationRecord? Record, AgentTurnStatus Status)> VerifyAsync(
        ReviewContext context,
        AgentAssignment verifier,
        IReadOnlyList<CandidateFinding> candidates,
        IReadOnlyList<MetadataAssessment>? metadata,
        PriorIssueMatcher priorIssues,
        DiagnosticsReport? diagnostics,
        CancellationToken cancellationToken)
    {
        // A request without candidates still has to verify the title and description.
        List<IReadOnlyList<CandidateFinding>> batches = candidates.Count == 0
            ? [[]]
            : candidates.Chunk(CandidatesPerTurn).Select(batch => (IReadOnlyList<CandidateFinding>)batch).ToList();
        VerdictReader reader = new(context.Text, priorIssues);
        DecisionSet decisions = new(context, candidates, reader);
        VerifierPrompts prompts = new(context, candidates, metadata, priorIssues, diagnostics, batches.Count);
        VerifierConversation conversation = new(turns, context, verifier, decisions);
        bool isAlternate = metadata is null;
        VerificationRecord? record = await conversation.RunAsync(batches, prompts, isAlternate, cancellationToken);
        if (record is not null)
        {
            record = record with { Verdicts = reader.LinkEarlierIssues(record.Verdicts) };
        }

        VerificationRecord? stored = record ?? (isAlternate ? conversation.CreateUnanswered() : null);
        if (stored is not null)
        {
            await reviews.SaveVerificationAsync(context.Job.Id, stored, cancellationToken);
        }

        return (record, conversation.LastStatus);
    }

    /// <summary>Adds an uncertain verdict for each candidate that still has no valid decision after the correction.</summary>
    private static Dictionary<string, CandidateVerdict> CompleteVerdicts(
        ReviewContext context,
        ReviewerResults reviewers,
        VerificationRecord primary,
        out List<string> undecided)
    {
        Dictionary<string, CandidateVerdict> verdicts = primary.Verdicts
            .ToDictionary(verdict => verdict.CandidateId, StringComparer.OrdinalIgnoreCase);
        undecided = [];
        foreach (CandidateFinding candidate in reviewers.Candidates)
        {
            if (verdicts.ContainsKey(candidate.CandidateId))
            {
                continue;
            }

            undecided.Add(candidate.CandidateId);
            verdicts[candidate.CandidateId] = new CandidateVerdict
            {
                CandidateId = candidate.CandidateId,
                Disposition = FindingDisposition.Uncertain,
                Priority = candidate.Priority,
                Reason = "The verifier gave no valid decision."
            };
        }

        return verdicts;
    }

    private async Task<SecondOpinions> GetSecondOpinionsAsync(
        ReviewContext context,
        VerifierRoster roster,
        ReviewerResults reviewers,
        PriorIssueMatcher priorIssues,
        DiagnosticsReport? diagnostics,
        VerificationRecord primary,
        VerificationRecord? saved,
        Dictionary<string, CandidateVerdict> verdicts,
        CancellationToken cancellationToken)
    {
        SecondOpinionPolicy policy = new(context.Project.Settings, reviewers, verdicts);
        IReadOnlyList<CandidateFinding> cases = policy.Select();
        if (cases.Count == 0)
        {
            return new SecondOpinions(cases, null, null);
        }

        if (saved is not null)
        {
            return new SecondOpinions(cases, saved, null);
        }

        AgentAssignment? alternate = roster.FindAlternate(primary.AgentKey);
        if (alternate is null)
        {
            return new SecondOpinions(cases, null, "No other verifier was left for the required second opinions.");
        }

        (VerificationRecord? record, AgentTurnStatus status) = await VerifyAsync(
            context,
            alternate,
            cases,
            metadata: null,
            priorIssues,
            diagnostics,
            cancellationToken);
        string? problem = record is null
            ? $"{turns.GetDisplayName(alternate.Agent)} gave no second opinion: {AgentTurns.Describe(status)}."
            : null;
        return new SecondOpinions(cases, record, problem);
    }

    private VerificationResult Settle(
        ReviewContext context,
        ReviewerResults reviewers,
        VerifierRoster roster,
        VerificationRecord primary,
        SecondOpinions second,
        Dictionary<string, CandidateVerdict> verdicts,
        List<string> undecided)
    {
        HashSet<string> confirmedTwice = new(StringComparer.Ordinal);
        int missing = ApplySecondOpinions(context, second, verdicts, confirmedTwice);
        List<string> problems = [];
        string? metadataProblem = (primary.Metadata.TitleAccurate, primary.Metadata.DescriptionAccurate) switch
        {
            (null, null) => "The title and description were not verified.",
            (null, _) => "The title was not verified.",
            (_, null) => "The description was not verified.",
            _ => null
        };
        AddWhen(problems, undecided.Count > 0, $"{undecided.Count} candidate(s) have no valid decision.");
        AddWhen(problems, metadataProblem is not null, metadataProblem ?? string.Empty);
        AddWhen(problems, missing > 0, $"{missing} required second opinion(s) are missing.");
        AddWhen(problems, second.Problem is not null, second.Problem ?? string.Empty);

        return new VerificationResult
        {
            Outcome = new VerificationOutcome
            {
                Completed = undecided.Count == 0 && missing == 0 && metadataProblem is null,
                FailureReason = problems.Count == 0 ? null : string.Join(" ", problems),
                PrimaryVerifier = turns.DescribePrimary(roster, primary.AgentKey),
                AlternateVerifier = second.Record is { Verdicts.Count: > 0 } answered
                    ? turns.GetDisplayName(answered.AgentKey)
                    : null,
                SecondOpinions = second.Cases.Count,
                Requested = primary.Requested,
                Effective = primary.Effective,
                Counts = Count(reviewers, verdicts)
            },
            Verdicts = verdicts,
            Metadata = primary.Metadata,
            PrimaryName = turns.GetDisplayName(primary.AgentKey),
            ConfirmedTwice = confirmedTwice
        };
    }

    /// <summary>Replaces the first verdict of each case with the settled one and returns how many opinions are missing.</summary>
    private static int ApplySecondOpinions(
        ReviewContext context,
        SecondOpinions second,
        Dictionary<string, CandidateVerdict> verdicts,
        HashSet<string> confirmedTwice)
    {
        VerdictAdjudicator adjudicator = new(context.Project.Settings);
        int missing = 0;
        foreach (CandidateFinding candidate in second.Cases)
        {
            CandidateVerdict? alternate = second.Find(candidate.CandidateId);
            if (alternate is null)
            {
                missing++;
                continue;
            }

            CandidateVerdict settled = adjudicator.Settle(candidate, verdicts[candidate.CandidateId], alternate);
            verdicts[candidate.CandidateId] = settled;
            if (settled.Disposition == FindingDisposition.Confirmed)
            {
                confirmedTwice.Add(candidate.CandidateId);
            }
        }

        return missing;
    }

    private static Dictionary<FindingDisposition, int> Count(
        ReviewerResults reviewers,
        Dictionary<string, CandidateVerdict> verdicts) =>
        reviewers.Candidates
            .GroupBy(candidate => verdicts[candidate.CandidateId].Disposition)
            .OrderBy(group => group.Key)
            .ToDictionary(group => group.Key, group => group.Count());

    private static void AddWhen(List<string> problems, bool condition, string problem)
    {
        if (condition)
        {
            problems.Add(problem);
        }
    }
}

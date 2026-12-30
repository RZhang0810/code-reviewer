using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

internal sealed class ReviewStore(IDatabase database, TimeProvider time) : IReviewStore
{
    private static readonly RowMapper<ReviewerRecord> Reviewers = new(
        "review_reviewers",
        ["job_id", "agent_key"],
        reader => reader.Json<ReviewerRecord>("record"));

    private static readonly RowMapper<VerificationRecord> Verifications = new(
        "review_verifications",
        ["job_id", "agent_key"],
        reader => reader.Json<VerificationRecord>("record"));

    private static readonly RowMapper<DiagnosticsReport> Diagnostics = new(
        "review_diagnostics",
        ["job_id"],
        reader => reader.Json<DiagnosticsReport>("report"));

    private static readonly RowMapper<Finding> Findings = new(
        "findings",
        ["instance_key", "project_id", "merge_request_iid", "issue_id"],
        reader => reader.Json<Finding>("finding"));

    private static readonly RowMapper<ReviewOutcome> Outcomes = new(
        "review_outcomes",
        ["job_id"],
        reader => reader.Json<ReviewOutcome>("outcome"));

    private static readonly RowMapper<ReviewBaseline> Baselines = new(
        "review_baselines",
        ["instance_key", "project_id", "merge_request_iid", "depth"],
        reader => new ReviewBaseline(
            reader.MergeRequest(),
            reader.Id("job_id"),
            reader.Json<RevisionIdentity>("revision"),
            reader.Name<ReviewDepth>("depth"),
            reader.Instant("completed_at")));

    public Task SaveReviewerAsync(Guid jobId, ReviewerRecord record, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            """
            INSERT INTO review_reviewers (job_id, agent_key, record, saved_at)
            VALUES ($job, $agent, $record, $now)
            ON CONFLICT (job_id, agent_key) DO UPDATE SET record = excluded.record, saved_at = excluded.saved_at
            """,
            command => command
                .With("$job", jobId)
                .With("$agent", record.Outcome.AgentKey)
                .With("$record", StoredJson.Write(record))
                .With("$now", time.GetUtcNow()),
            cancellationToken);

    public Task<IReadOnlyList<ReviewerRecord>> ListReviewersAsync(Guid jobId, CancellationToken cancellationToken) =>
        database.ListAsync(
            "SELECT * FROM review_reviewers WHERE job_id = $job ORDER BY agent_key",
            command => command.With("$job", jobId),
            Reviewers,
            cancellationToken);

    public Task SaveVerificationAsync(Guid jobId, VerificationRecord record, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            """
            INSERT INTO review_verifications (job_id, is_alternate, agent_key, record, saved_at)
            VALUES ($job, $alternate, $agent, $record, $now)
            ON CONFLICT (job_id, is_alternate, agent_key)
            DO UPDATE SET record = excluded.record, saved_at = excluded.saved_at
            """,
            command => command
                .With("$job", jobId)
                .With("$alternate", record.IsAlternate)
                .With("$agent", record.AgentKey)
                .With("$record", StoredJson.Write(record))
                .With("$now", time.GetUtcNow()),
            cancellationToken);

    /// <summary>The primary verifier comes first.</summary>
    public Task<IReadOnlyList<VerificationRecord>> ListVerificationsAsync(
        Guid jobId,
        CancellationToken cancellationToken) =>
        database.ListAsync(
            "SELECT * FROM review_verifications WHERE job_id = $job ORDER BY is_alternate, agent_key",
            command => command.With("$job", jobId),
            Verifications,
            cancellationToken);

    public Task SaveDiagnosticsAsync(Guid jobId, DiagnosticsReport report, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            """
            INSERT INTO review_diagnostics (job_id, report, saved_at)
            VALUES ($job, $report, $now)
            ON CONFLICT (job_id) DO UPDATE SET report = excluded.report, saved_at = excluded.saved_at
            """,
            command => command
                .With("$job", jobId)
                .With("$report", StoredJson.Write(report))
                .With("$now", time.GetUtcNow()),
            cancellationToken);

    public Task<DiagnosticsReport?> GetDiagnosticsAsync(Guid jobId, CancellationToken cancellationToken) =>
        database.FindAsync(
            "SELECT * FROM review_diagnostics WHERE job_id = $job",
            command => command.With("$job", jobId),
            Diagnostics,
            cancellationToken);

    public Task SaveTurnAsync(AgentTurnRecord record, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            """
            INSERT INTO agent_turns (
                job_id, instance_key, project_id, merge_request_iid, agent_key, role, status, requested, effective,
                input_tokens, cached_input_tokens, output_tokens, started_at, duration, problem)
            VALUES (
                $job, $instance, $project, $iid, $agent, $role, $status, $requested, $effective,
                $inputTokens, $cachedInputTokens, $outputTokens, $started, $duration, $problem)
            """,
            command => command
                .With("$job", record.JobId)
                .With(record.MergeRequest)
                .With("$agent", record.AgentKey)
                .With("$role", record.Role)
                .With("$status", record.Status)
                .With("$requested", StoredJson.Write(record.Requested))
                .With("$effective", record.Effective is null ? null : StoredJson.Write(record.Effective))
                .With("$inputTokens", record.InputTokens)
                .With("$cachedInputTokens", record.CachedInputTokens)
                .With("$outputTokens", record.OutputTokens)
                .With("$started", record.StartedAt)
                .With("$duration", record.Duration)
                .With("$problem", record.Problem),
            cancellationToken);

    public Task SaveFindingAsync(Finding finding, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            """
            INSERT INTO findings (
                instance_key, project_id, merge_request_iid, issue_id, status, first_job_id, last_job_id, finding,
                created_at, updated_at)
            VALUES ($instance, $project, $iid, $issue, $status, $firstJob, $lastJob, $finding, $now, $now)
            ON CONFLICT (instance_key, project_id, merge_request_iid, issue_id) DO UPDATE
            SET status = excluded.status,
                first_job_id = excluded.first_job_id,
                last_job_id = excluded.last_job_id,
                finding = excluded.finding,
                updated_at = excluded.updated_at
            """,
            command => command
                .With(finding.MergeRequest)
                .With("$issue", finding.IssueId)
                .With("$status", finding.Status)
                .With("$firstJob", finding.FirstJobId)
                .With("$lastJob", finding.LastJobId)
                .With("$finding", StoredJson.Write(finding))
                .With("$now", time.GetUtcNow()),
            cancellationToken);

    /// <summary>In the order the findings were first saved.</summary>
    public Task<IReadOnlyList<Finding>> ListFindingsAsync(
        MergeRequestKey mergeRequest,
        CancellationToken cancellationToken) =>
        database.ListAsync(
            """
            SELECT *
            FROM findings
            WHERE instance_key = $instance AND project_id = $project AND merge_request_iid = $iid
            ORDER BY created_at, issue_id
            """,
            command => command.With(mergeRequest),
            Findings,
            cancellationToken);

    public Task SaveOutcomeAsync(ReviewOutcome outcome, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            """
            INSERT INTO review_outcomes (
                job_id, instance_key, project_id, merge_request_iid, effective_scope, state, outcome, saved_at)
            VALUES ($job, $instance, $project, $iid, $scope, $state, $outcome, $now)
            ON CONFLICT (job_id) DO UPDATE
            SET effective_scope = excluded.effective_scope,
                state = excluded.state,
                outcome = excluded.outcome,
                saved_at = excluded.saved_at
            """,
            command => command
                .With("$job", outcome.JobId)
                .With(outcome.MergeRequest)
                .With("$scope", outcome.EffectiveScope)
                .With("$state", outcome.State)
                .With("$outcome", StoredJson.Write(outcome))
                .With("$now", time.GetUtcNow()),
            cancellationToken);

    public async Task<ReviewOutcome?> GetOutcomeAsync(Guid jobId, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await database.OpenAsync(cancellationToken);
        return await FindOutcomeAsync(connection, jobId, cancellationToken);
    }

    /// <summary>Ordered by job, because only one job per merge request runs at a time and clocks can change.</summary>
    public Task<IReadOnlyList<ReviewOutcome>> ListOutcomesAsync(
        MergeRequestKey mergeRequest,
        int limit,
        CancellationToken cancellationToken) =>
        database.ListAsync(
            """
            SELECT outcome.*
            FROM review_outcomes AS outcome
            JOIN review_jobs AS job ON job.id = outcome.job_id
            WHERE outcome.instance_key = $instance
              AND outcome.project_id = $project
              AND outcome.merge_request_iid = $iid
            ORDER BY job.sequence DESC
            LIMIT $limit
            """,
            command => command.With(mergeRequest).With("$limit", limit),
            Outcomes,
            cancellationToken);

    public Task<bool> TryAdvanceBaselineAsync(
        ReviewBaseline baseline,
        string owner,
        CancellationToken cancellationToken)
    {
        return database.WriteAsync(
            async (connection, _, token) =>
            {
                DateTimeOffset now = time.GetUtcNow();
                ReviewJob? job = await ReviewJobRows.FindOwnedAsync(connection, baseline.JobId, owner, now, token);
                if (job is null || !IsFullReviewOf(job, baseline))
                {
                    return false;
                }

                ReviewOutcome? outcome = await FindOutcomeAsync(connection, baseline.JobId, token);
                if (outcome is null || !IsEligible(outcome, baseline))
                {
                    return false;
                }

                await SaveBaselineAsync(connection, baseline, token);
                return true;
            },
            cancellationToken);
    }

    /// <summary>There is at most one baseline per depth.</summary>
    public async Task<ReviewBaseline?> GetBaselineAsync(
        MergeRequestKey mergeRequest,
        ReviewDepth minimumDepth,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ReviewBaseline> newestFirst = await database.ListAsync(
            """
            SELECT baseline.*
            FROM review_baselines AS baseline
            JOIN review_jobs AS job ON job.id = baseline.job_id
            WHERE baseline.instance_key = $instance
              AND baseline.project_id = $project
              AND baseline.merge_request_iid = $iid
            ORDER BY job.sequence DESC
            """,
            command => command.With(mergeRequest),
            Baselines,
            cancellationToken);
        return newestFirst.FirstOrDefault(baseline => baseline.Depth >= minimumDepth);
    }

    /// <summary>An incremental request that was widened to a full review counts. The effective scope decides.</summary>
    private static bool IsFullReviewOf(ReviewJob job, ReviewBaseline baseline) =>
        job.MergeRequest == baseline.MergeRequest
        && job.EffectiveScope == ReviewScopeKind.Full
        && IsSameHead(job.Revision, baseline.Revision);

    private static bool IsEligible(ReviewOutcome outcome, ReviewBaseline baseline) =>
        outcome.MergeRequest == baseline.MergeRequest
        && outcome.State == JobState.Completed
        && outcome.PublicationCompleted
        && outcome.EffectiveScope == ReviewScopeKind.Full
        && outcome.Depth == baseline.Depth
        && IsSameHead(outcome.Revision, baseline.Revision);

    private static bool IsSameHead(RevisionIdentity? left, RevisionIdentity right) =>
        string.Equals(left?.HeadSha, right.HeadSha, StringComparison.OrdinalIgnoreCase);

    private static Task<ReviewOutcome?> FindOutcomeAsync(
        SqliteConnection connection,
        Guid jobId,
        CancellationToken cancellationToken) =>
        connection.FindAsync(
            "SELECT * FROM review_outcomes WHERE job_id = $job",
            command => command.With("$job", jobId),
            Outcomes,
            cancellationToken);

    private static Task<int> SaveBaselineAsync(
        SqliteConnection connection,
        ReviewBaseline baseline,
        CancellationToken cancellationToken) =>
        connection.ExecuteAsync(
            """
            INSERT INTO review_baselines (
                instance_key, project_id, merge_request_iid, depth, job_id, revision, completed_at)
            VALUES ($instance, $project, $iid, $depth, $job, $revision, $completed)
            ON CONFLICT (instance_key, project_id, merge_request_iid, depth) DO UPDATE
            SET job_id = excluded.job_id, revision = excluded.revision, completed_at = excluded.completed_at
            """,
            command => command
                .With(baseline.MergeRequest)
                .With("$depth", baseline.Depth)
                .With("$job", baseline.JobId)
                .With("$revision", StoredJson.Write(baseline.Revision))
                .With("$completed", baseline.CompletedAt),
            cancellationToken);
}

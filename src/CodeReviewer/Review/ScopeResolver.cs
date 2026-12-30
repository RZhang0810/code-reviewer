using CodeReviewer.Checkout;
using CodeReviewer.Persistence;
using CodeReviewer.Secrets;

namespace CodeReviewer.Review;

/// <summary>Settles the effective scope of a job. A decision that was already saved is kept after a restart.</summary>
internal sealed class ScopeResolver(
    ISourceInspector inspector,
    IReviewStore reviews,
    ISecretRedactor redactor)
{
    private const int MaxNoteLength = 400;
    private const int MaxNamedFiles = 5;

    public async Task<ScopeDecision> ResolveAsync(
        ProjectContext project,
        ReviewJob job,
        RevisionIdentity revision,
        ICheckoutLease lease,
        ChangeSet full,
        IReadOnlyList<Finding> findings,
        CancellationToken cancellationToken)
    {
        bool decided = job.Revision is not null && job.EffectiveScope is not null;
        ReviewScopeKind kind = decided && job.EffectiveScope is ReviewScopeKind saved ? saved : job.Request.Scope.Kind;
        return kind switch
        {
            ReviewScopeKind.Focused => Focus(job.Request.Scope.Focus, full),
            ReviewScopeKind.Recheck => await RecheckAsync(job, full, findings, cancellationToken),
            ReviewScopeKind.Incremental when decided && job.IncrementalFromSha is string from =>
                await ResumeIncrementalAsync(project, revision, lease, full, from, cancellationToken),
            ReviewScopeKind.Incremental =>
                await DecideIncrementalAsync(project, job, revision, lease, full, cancellationToken),
            _ => Full(full, decided ? job.ScopeNote : null)
        };
    }

    private static ScopeDecision Full(ChangeSet full, string? note) => new()
    {
        Kind = ReviewScopeKind.Full,
        Note = note,
        Changes = full,
        Files = full.EligibleFiles.ToList(),
        Excluded = Exclude(full.Files)
    };

    private ScopeDecision Focus(string? requested, ChangeSet full)
    {
        FocusMatch match = FocusResolver.Resolve(requested, full.Files);
        List<ChangedFile> named = match.Files.Where(file => file.Exclusion is null).ToList();
        List<ChangedFile> eligible = full.EligibleFiles.ToList();
        string label = $"\"{redactor.Summarize(requested, 100)}\"";
        if (named.Count > 0)
        {
            return new ScopeDecision
            {
                Kind = ReviewScopeKind.Focused,
                Note = Shorten($"The focus {label} names {named.Count} of {eligible.Count} eligible changed files: {NameFiles(named)}."),
                Changes = full,
                Files = named,
                Excluded = Exclude(match.Files),
                Focus = match
            };
        }

        string reason = match.Files.Count > 0
            ? "names only files that are excluded from review"
            : "names no changed file";
        return new ScopeDecision
        {
            Kind = ReviewScopeKind.Focused,
            Note = Shorten($"The focus {label} {reason}, so all {eligible.Count} eligible changed files stay in scope and are checked for relevance to it."),
            Changes = full,
            Files = eligible,
            Excluded = Exclude(full.Files),
            Focus = match
        };
    }

    private async Task<ScopeDecision> DecideIncrementalAsync(
        ProjectContext project,
        ReviewJob job,
        RevisionIdentity revision,
        ICheckoutLease lease,
        ChangeSet full,
        CancellationToken cancellationToken)
    {
        ReviewBaseline? baseline =
            await reviews.GetBaselineAsync(job.MergeRequest, job.Request.Depth, cancellationToken);
        if (baseline is null)
        {
            return Expand(full, "there is no complete, published full review at this depth to start from");
        }

        string head = baseline.Revision.HeadSha;
        if (!string.Equals(baseline.Revision.TargetBranch, revision.TargetBranch, StringComparison.Ordinal))
        {
            return Expand(full, "the target branch changed since the last complete full review");
        }

        if (!string.Equals(baseline.Revision.BaseSha, revision.BaseSha, StringComparison.Ordinal))
        {
            return Expand(full, "the base commit changed since the last complete full review");
        }

        if (!await HasCompleteCoverageAsync(baseline, cancellationToken))
        {
            return Expand(full, "the coverage of the last full review could not be confirmed");
        }

        if (!await IsAncestorAsync(project, revision, lease, head, cancellationToken))
        {
            return Expand(full, $"the last fully reviewed commit {Short(head)} is not confirmed as an ancestor of the current head");
        }

        return await CompareIncrementalAsync(revision, lease, full, head, cancellationToken);
    }

    /// <summary>
    /// Saved reviewer results cover the saved scope, so a restart must not widen it. When the baseline commit cannot be
    /// confirmed again, another attempt is better than mixing two scopes in one result.
    /// </summary>
    private async Task<ScopeDecision> ResumeIncrementalAsync(
        ProjectContext project,
        RevisionIdentity revision,
        ICheckoutLease lease,
        ChangeSet full,
        string from,
        CancellationToken cancellationToken)
    {
        if (!await IsAncestorAsync(project, revision, lease, from, cancellationToken))
        {
            throw new ReviewFailedException(
                "The commit that this incremental review starts from is currently not available.",
                retryable: true);
        }

        return await CompareIncrementalAsync(revision, lease, full, from, cancellationToken);
    }

    private async Task<bool> IsAncestorAsync(
        ProjectContext project,
        RevisionIdentity revision,
        ICheckoutLease lease,
        string sha,
        CancellationToken cancellationToken) =>
        string.Equals(sha, revision.HeadSha, StringComparison.Ordinal)
        || await inspector.IsAncestorAsync(project, lease, sha, cancellationToken);

    private async Task<bool> HasCompleteCoverageAsync(ReviewBaseline baseline, CancellationToken cancellationToken)
    {
        ReviewOutcome? outcome = await reviews.GetOutcomeAsync(baseline.JobId, cancellationToken);
        return outcome is { State: JobState.Completed, EffectiveScope: ReviewScopeKind.Full, PublicationCompleted: true }
            && outcome.Coverage.IsComplete;
    }

    private async Task<ScopeDecision> CompareIncrementalAsync(
        RevisionIdentity revision,
        ICheckoutLease lease,
        ChangeSet full,
        string from,
        CancellationToken cancellationToken)
    {
        if (string.Equals(from, revision.HeadSha, StringComparison.Ordinal))
        {
            return new ScopeDecision
            {
                Kind = ReviewScopeKind.Incremental,
                Note = $"Nothing changed since the last complete full review of commit {Short(from)}. Only the title and description are assessed again.",
                IncrementalFromSha = from,
                Changes = new ChangeSet(from, revision.HeadSha, [], new Dictionary<string, IReadOnlyList<DiffLine>>(), []),
                Files = [],
                Excluded = []
            };
        }

        ChangeSet since = await inspector.CompareAsync(lease, from, revision.HeadSha, cancellationToken);
        HashSet<string> inMergeRequest = full.Files.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        if (since.EligibleFiles.Any(file => !inMergeRequest.Contains(file.Path)))
        {
            return Expand(full, "eligible files changed since the last complete full review are no longer in the merge request diff");
        }

        List<ChangedFile> relevant = since.Files.Where(file => inMergeRequest.Contains(file.Path)).ToList();
        ChangeSet changes = since with
        {
            Files = relevant,
            HunkLines = since.HunkLines
                .Where(entry => inMergeRequest.Contains(entry.Key))
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal)
        };
        IEnumerable<SkippedFile> reverted = since.Files
            .Where(file => !inMergeRequest.Contains(file.Path))
            .Select(file => new SkippedFile(
                file.Path,
                "Changed since the last full review, but no longer part of the merge request diff",
                Expected: true));
        List<ChangedFile> eligible = changes.EligibleFiles.ToList();
        return new ScopeDecision
        {
            Kind = ReviewScopeKind.Incremental,
            Note = $"Covers the changes since the last complete full review of commit {Short(from)}: {eligible.Count} eligible files.",
            IncrementalFromSha = from,
            Changes = changes,
            Files = eligible,
            Excluded = [.. Exclude(relevant), .. reverted]
        };
    }

    private async Task<ScopeDecision> RecheckAsync(
        ReviewJob job,
        ChangeSet full,
        IReadOnlyList<Finding> findings,
        CancellationToken cancellationToken)
    {
        if (findings.Count == 0)
        {
            throw new ReviewFailedException("There are no earlier findings to recheck.", retryable: false);
        }

        // A saved verification can be partial. Keep its decisions without dropping the rest of the original scope.
        IReadOnlyList<VerificationRecord> records = await reviews.ListVerificationsAsync(job.Id, cancellationToken);
        HashSet<string> alreadyDecided = records
            .SelectMany(record => record.Rechecks)
            .Select(result => result.IssueId)
            .ToHashSet(StringComparer.Ordinal);
        bool hasOpen = findings.Any(finding => finding.Status is FindingStatus.Open or FindingStatus.Uncertain);
        List<Finding> rechecked = findings
            .Where(finding => alreadyDecided.Contains(finding.IssueId)
                || finding.Status is FindingStatus.Open or FindingStatus.Uncertain
                || (!hasOpen && finding.Status == FindingStatus.Fixed))
            .ToList();

        // A dismissed-only recheck can restart after a partial answer, before any status has been applied.
        if (rechecked.Count == 0
            || findings.All(finding => finding.Status == FindingStatus.Dismissed && finding.LastJobId != job.Id))
        {
            rechecked = findings.ToList();
        }

        List<ChangedFile> files = full.Files
            .Where(file => rechecked.Any(finding => IsLocatedIn(finding, file)))
            .ToList();
        string subject = rechecked.Count == 1 ? "1 earlier finding" : $"{rechecked.Count} earlier findings";
        return new ScopeDecision
        {
            Kind = ReviewScopeKind.Recheck,
            Note = Shorten($"Covers only {subject}: {string.Join(", ", rechecked.Select(finding => finding.IssueId))}."),
            Changes = full,
            Files = files.Where(file => file.Exclusion is null).ToList(),
            Excluded = Exclude(files),
            Rechecked = rechecked
        };
    }

    /// <summary>True when the finding's path is the file's current or former path.</summary>
    public static bool IsLocatedIn(Finding finding, ChangedFile file) =>
        IsPathOf(finding.Location.NewPath, file) || IsPathOf(finding.Location.OldPath, file);

    private static bool IsPathOf(string path, ChangedFile file) =>
        path.Length > 0
        && (string.Equals(path, file.NewPath, StringComparison.Ordinal)
            || string.Equals(path, file.OldPath, StringComparison.Ordinal));

    private static ScopeDecision Expand(ChangeSet full, string reason) =>
        Full(full, $"An incremental review was requested, but {reason}. This review covers the full merge request instead.");

    private static List<SkippedFile> Exclude(IEnumerable<ChangedFile> files) => files
        .Where(file => file.Exclusion is not null)
        .Select(file => new SkippedFile(file.Path, file.Exclusion ?? string.Empty, Expected: true))
        .ToList();

    private static string NameFiles(List<ChangedFile> files)
    {
        string names = string.Join(", ", files.Take(MaxNamedFiles).Select(file => file.Path));
        return files.Count > MaxNamedFiles ? $"{names} and {files.Count - MaxNamedFiles} more" : names;
    }

    private string Shorten(string note) => redactor.Summarize(note, MaxNoteLength);

    private static string Short(string sha) => sha.Length > 8 ? sha[..8] : sha;
}

using System.Text.Json;
using CodeReviewer.Review.Wire;

namespace CodeReviewer.Review;

/// <summary>Accumulates and validates everything one reviewer returned across its turns in one job.</summary>
internal sealed class ReviewerAssessment(ReviewContext context)
{
    public const int MaxCandidatesPerResponse = 10;

    private const int MaxLimitations = 20;

    private readonly CandidateValidator _validator = new(context.Paths, context.Text);
    private readonly List<CandidateFinding> _accepted = [];
    private readonly List<RejectedCandidate> _rejected = [];
    private readonly HashSet<string> _inspected = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SkippedFile> _skipped = new(StringComparer.Ordinal);
    private IReadOnlyList<string> _limitations = [];
    private string? _responseProblem;
    private string? _metadataProblem;
    private string? _coverageProblem;
    private bool _reportedComplete;

    /// <summary>True once one answer passed the checks of its schema, revision and scope.</summary>
    public bool HasUsableResponse { get; private set; }

    /// <summary>True when the last answer as a whole could not be used.</summary>
    public bool LastResponseRejected => _responseProblem is not null;

    public bool MoreFindingsRemain { get; private set; }

    /// <summary>Findings that were dropped because the reviewer itself said that the merge request did not introduce them.</summary>
    public int PreExistingCount { get; private set; }
    public IReadOnlyList<CandidateFinding> Accepted => _accepted;
    public IReadOnlyList<RejectedCandidate> Rejected => _rejected;
    public IReadOnlyList<string> Limitations => _limitations;
    public MetadataAssessment Metadata { get; private set; } = MetadataAssessment.NotVerified;

    public IReadOnlyList<string> InspectedFiles =>
        context.Evidence.EligiblePaths.Where(_inspected.Contains).ToList();

    /// <summary>Eligible files that this reviewer did not cover, whether it said so or not.</summary>
    public IReadOnlyList<SkippedFile> SkippedFiles =>
        context.Evidence.EligiblePaths.Where(path => !_inspected.Contains(path)).Select(DescribeSkipped).ToList();

    public IReadOnlyList<SkippedFile> CoverageGaps => SkippedFiles.Where(file => !file.Expected).ToList();

    public void RejectResponse(string problem) => _responseProblem = problem;

    public void Apply(string? json)
    {
        if (!WireJson.TryRead(json ?? string.Empty, out ReviewerResponse? response, out string problem))
        {
            RejectResponse(problem);
            return;
        }

        string? mismatch = FindMismatch(response);
        if (mismatch is not null)
        {
            RejectResponse(mismatch);
            return;
        }

        _responseProblem = null;
        HasUsableResponse = true;
        _reportedComplete = WireJson.TryReadName(response.CompletionState, out AssessmentState state)
            && state == AssessmentState.Complete;
        _limitations = response.Limitations
            .Select(limitation => context.Text.Summarize(limitation, 500))
            .Where(limitation => limitation.Length > 0)
            .Take(MaxLimitations)
            .ToList();
        ApplyCoverage(response);
        int preExistingBefore = PreExistingCount;
        ApplyCandidates(response);

        // The most severe findings come first. After an answer with nothing but pre-existing problems, another batch would
        // only cost time.
        bool onlyPreExisting = response.Candidates.Count > 0
            && PreExistingCount - preExistingBefore == response.Candidates.Count;
        MoreFindingsRemain = response.MoreFindingsRemain && !onlyPreExisting;
        ApplyMetadata(response.Metadata);
    }

    /// <summary>Precise problems for a correction request. Empty when the assessment is acceptable.</summary>
    public IReadOnlyList<string> FindProblems()
    {
        if (_responseProblem is not null)
        {
            return [$"The whole answer was refused. {_responseProblem}"];
        }

        List<string> problems = _rejected
            .Select(candidate => $"Finding {candidate.LocalId} was refused. {candidate.Problem}")
            .ToList();
        int gaps = CoverageGaps.Count;
        if (gaps > 0)
        {
            problems.Add(
                _coverageProblem
                ?? $"{gaps} eligible files are not reported as inspected. See `files-to-account-for`.");
        }

        if (!_reportedComplete)
        {
            problems.Add(
                "`completionState` is not Complete. Finish the open parts now, or keep Incomplete and name the exact "
                + "reason in `limitations`.");
        }

        if (_metadataProblem is not null)
        {
            problems.Add(_metadataProblem);
        }

        return problems;
    }

    /// <summary>Short publishable reasons why the assessment is incomplete. They contain no text from the model.</summary>
    public IReadOnlyList<string> DescribeGaps()
    {
        List<string> gaps = [];
        AddWhen(gaps, LastResponseRejected, "its last answer did not pass validation");
        AddWhen(gaps, _rejected.Count > 0, $"{_rejected.Count} proposed finding(s) did not pass validation");
        AddWhen(gaps, HasUsableResponse && CoverageGaps.Count > 0, $"{CoverageGaps.Count} eligible file(s) were not inspected");
        AddWhen(gaps, HasUsableResponse && !_reportedComplete, "it reported an incomplete assessment");
        AddWhen(gaps, HasUsableResponse && _metadataProblem is not null, "it did not assess the title and description");
        return gaps;
    }

    private static void AddWhen(List<string> reasons, bool condition, string reason)
    {
        if (condition)
        {
            reasons.Add(reason);
        }
    }

    private string? FindMismatch(ReviewerResponse response)
    {
        if (response.SchemaVersion != WireJson.SchemaVersion)
        {
            return $"`schemaVersion` must be {WireJson.SchemaVersion}.";
        }

        if (!string.Equals(response.Revision.Trim(), context.Revision.HeadSha, StringComparison.OrdinalIgnoreCase))
        {
            return "`revision` is not the full pinned head commit of this request. Assess that exact commit.";
        }

        return WireJson.TryReadName(response.Scope, out ReviewScopeKind scope) && scope == context.Scope
            ? null
            : $"`scope` must be {context.Scope}, the scope of this request.";
    }

    private void ApplyCoverage(ReviewerResponse response)
    {
        HashSet<string> skippedNow = new(StringComparer.Ordinal);
        foreach (WireSkippedFile skipped in response.SkippedFiles.OfType<WireSkippedFile>())
        {
            if (context.Paths.FindEligible(skipped.Path) is string path && !_inspected.Contains(path))
            {
                _skipped[path] = ReadSkipped(path, skipped);
                skippedNow.Add(path);
            }
        }

        // The short form covers every file that is not skipped, so a skipped path that cannot be matched must not vanish.
        WireSkippedFile? unknown = response.SkippedFiles
            .OfType<WireSkippedFile>()
            .FirstOrDefault(skipped => !context.Paths.TryFindChanged(skipped.Path, out _));
        _coverageProblem = response.AllOtherFilesInspected && unknown is not null
            ? $"`skippedFiles` names \"{context.Text.Summarize(unknown.Path)}\", which is not a file of this merge request. "
                + "`allOtherFilesInspected` was therefore not applied. Use the exact paths from `files-to-account-for`."
            : null;
        IEnumerable<string?> inspectedNow = response.AllOtherFilesInspected && unknown is null
            ? context.Evidence.EligiblePaths
            : response.InspectedFiles;

        // A file that one answer lists as both inspected and skipped counts as skipped.
        foreach (string? inspected in inspectedNow)
        {
            if (context.Paths.FindEligible(inspected) is string path && !skippedNow.Contains(path))
            {
                _inspected.Add(path);
                _skipped.Remove(path);
            }
        }
    }

    /// <summary>Only a focused review may leave out an eligible file, and only because it does not relate to the focus.</summary>
    private SkippedFile ReadSkipped(string path, WireSkippedFile skipped)
    {
        string reason = context.Text.Summarize(skipped.Reason);
        bool accepted = context.Scope == ReviewScopeKind.Focused
            && WireJson.TryReadName(skipped.Kind, out SkipKind kind)
            && kind == SkipKind.NotRelevantToFocus
            && reason.Length > 0;
        return new SkippedFile(path, reason.Length > 0 ? reason : "Skipped without a reason.", accepted);
    }

    private SkippedFile DescribeSkipped(string path) =>
        _skipped.GetValueOrDefault(path) ?? new SkippedFile(path, "The reviewer did not account for this file.", Expected: false);

    private void ApplyCandidates(ReviewerResponse response)
    {
        foreach (WireWithdrawal withdrawal in response.WithdrawnCandidates.OfType<WireWithdrawal>())
        {
            string id = withdrawal.LocalId.Trim();
            _rejected.RemoveAll(rejected => string.Equals(rejected.LocalId, id, StringComparison.OrdinalIgnoreCase));
        }

        int position = 0;
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement element in response.Candidates)
        {
            position++;
            ApplyCandidate(element, position, seen);
        }
    }

    private void ApplyCandidate(JsonElement element, int position, HashSet<string> seen)
    {
        string id = ReadLocalId(element, position);
        string? title = WireJson.PeekText(element, "title") is string text ? context.Text.Summarize(text, 200) : null;
        WireJson.TryRead(element, out WireCandidate? wire, out string problem);
        if (wire is { IntroducedByMergeRequest: false })
        {
            DiscardPreExisting(id, title);
            return;
        }

        if (position > MaxCandidatesPerResponse)
        {
            Reject(new RejectedCandidate(
                id,
                title,
                $"The answer had more than {MaxCandidatesPerResponse} findings. Send this one again."));
            return;
        }

        if (!seen.Add(id))
        {
            RejectDuplicateId(id, title);
            return;
        }

        if (wire is null)
        {
            Reject(new RejectedCandidate(id, title, problem));
            return;
        }

        CandidateFinding? candidate = _validator.Validate(wire, out problem);
        if (candidate is null)
        {
            Reject(new RejectedCandidate(id, title, problem));
            return;
        }

        Accept(candidate with { CandidateId = id });
    }

    /// <summary>
    /// Drops a problem that the reviewer itself calls pre-existing. It cannot become a finding, so it needs neither a
    /// correction nor a verification.
    /// </summary>
    private void DiscardPreExisting(string id, string? title)
    {
        PreExistingCount++;
        _rejected.RemoveAll(rejected =>
            string.Equals(rejected.LocalId, id, StringComparison.OrdinalIgnoreCase)
            || (title is not null && string.Equals(rejected.Title, title, StringComparison.OrdinalIgnoreCase)));
    }

    private void Accept(CandidateFinding candidate)
    {
        CandidateFinding? existing = _accepted.Find(accepted =>
            string.Equals(accepted.CandidateId, candidate.CandidateId, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            // Sending an accepted finding again in a later turn is harmless. The same ID for another finding is not.
            if (!IsSameFinding(existing, candidate))
            {
                RejectDuplicateId(candidate.CandidateId, candidate.Title);
            }

            return;
        }

        _accepted.Add(candidate);
        _rejected.RemoveAll(rejected => rejected.IsResolvedBy(candidate));
    }

    private void RejectDuplicateId(string id, string? title) => Reject(new RejectedCandidate(
        id,
        title,
        $"The local ID is already used by another finding. Send the finding \"{title}\" again with a new ID.",
        DuplicateId: true));

    private void Reject(RejectedCandidate candidate)
    {
        _rejected.RemoveAll(existing =>
            existing.DuplicateId == candidate.DuplicateId
            && string.Equals(existing.LocalId, candidate.LocalId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(existing.Title, candidate.Title, StringComparison.OrdinalIgnoreCase));
        _rejected.Add(candidate);
    }

    private static bool IsSameFinding(CandidateFinding first, CandidateFinding second) =>
        string.Equals(first.Title, second.Title, StringComparison.OrdinalIgnoreCase)
        || (first.Location == second.Location
            && string.Equals(first.RootCause, second.RootCause, StringComparison.OrdinalIgnoreCase));

    private string ReadLocalId(JsonElement element, int position)
    {
        string id = context.Text.Summarize(WireJson.PeekText(element, "localId"), 40);
        return id.Length > 0 ? id : $"#{position}";
    }

    private void ApplyMetadata(WireMetadata metadata)
    {
        FieldReader fields = new(context.Text);
        MetadataAssessment? assessment = MetadataReader.Read(metadata, fields);
        if (assessment is null)
        {
            // An assessment from an earlier turn stays valid when a later answer repeats it badly.
            _metadataProblem = Metadata == MetadataAssessment.NotVerified
                ? $"`metadata` was refused. {fields.Problem}"
                : null;
            return;
        }

        Metadata = assessment;
        _metadataProblem = null;
    }
}

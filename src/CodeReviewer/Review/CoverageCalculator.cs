using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <summary>Compares the files that every answering reviewer covered with the files eligible for review.</summary>
internal static class CoverageCalculator
{
    public static ReviewCoverage Calculate(ReviewEvidence evidence, ReviewerResults reviewers)
    {
        List<ReviewerOutcome> outcomes = reviewers.Usable.Select(record => record.Outcome).ToList();
        List<HashSet<string>> inspected = outcomes
            .Select(outcome => outcome.InspectedFiles.ToHashSet(StringComparer.Ordinal))
            .ToList();
        List<Dictionary<string, SkippedFile>> accepted = outcomes.Select(GetAcceptedSkips).ToList();

        List<string> missing = [];
        List<SkippedFile> irrelevant = [];
        foreach (string path in evidence.EligiblePaths)
        {
            bool covered = Enumerable.Range(0, outcomes.Count)
                .All(index => inspected[index].Contains(path) || accepted[index].ContainsKey(path));
            if (!covered || outcomes.Count == 0)
            {
                missing.Add(path);
            }
            else if (!inspected.Exists(files => files.Contains(path)))
            {
                irrelevant.Add(accepted[0][path]);
            }
        }

        return new ReviewCoverage(
            evidence.EligiblePaths.Count,
            evidence.EligiblePaths.Count - missing.Count - irrelevant.Count,
            missing,
            [.. evidence.Excluded, .. irrelevant],
            GetGaps(evidence));
    }

    /// <summary>Preparation gaps, plus unexpected exclusions that preparation did not already describe as a gap.</summary>
    public static IReadOnlyList<string> GetGaps(ReviewEvidence evidence) =>
    [
        .. evidence.Gaps,
        .. evidence.Excluded
            .Where(file => !file.Expected && !evidence.Gaps.Any(gap => gap.Contains(file.Path, StringComparison.Ordinal)))
            .Select(file => $"{file.Path}: {file.Reason}")
    ];

    private static Dictionary<string, SkippedFile> GetAcceptedSkips(ReviewerOutcome outcome) =>
        outcome.SkippedFiles.Where(file => file.Expected).ToDictionary(file => file.Path, StringComparer.Ordinal);
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <summary>
/// Gives candidates anonymous IDs in an order that does not reveal their reviewers. The result depends only on the
/// saved content, so repeating it after a restart gives the same IDs.
/// </summary>
internal static class CandidateNumbering
{
    public static IReadOnlyList<ReviewerRecord> Assign(Guid jobId, IReadOnlyList<ReviewerRecord> records)
    {
        List<(CandidateFinding Candidate, int Record)> ordered = records
            .SelectMany((record, index) => record.Candidates.Select(candidate => (Candidate: candidate, Record: index)))
            .OrderBy(item => item.Candidate.Location.Path, StringComparer.Ordinal)
            .ThenBy(item => item.Candidate.Location.StartLine ?? 0)
            .ThenBy(item => Hash(jobId, item.Candidate), StringComparer.Ordinal)
            .ToList();
        ILookup<int, CandidateFinding> numbered = ordered
            .Select((item, index) => (item.Record, Candidate: item.Candidate with { CandidateId = $"C-{index + 1:00}" }))
            .ToLookup(item => item.Record, item => item.Candidate);
        return records
            .Select((record, index) => record with { Candidates = numbered[index].ToList() })
            .ToList();
    }

    private static string Hash(Guid jobId, CandidateFinding candidate)
    {
        // The current ID is a reviewer's local ID the first time and the final ID after a restart, so it must not count.
        string content = JsonSerializer.Serialize(candidate with { CandidateId = string.Empty }, JsonDefaults.Compact);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{jobId:N}\n{content}")));
    }
}

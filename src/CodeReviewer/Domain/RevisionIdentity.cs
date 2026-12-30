namespace CodeReviewer.Domain;

/// <summary>Everything that identifies the exact diff a review covers.</summary>
public sealed record RevisionIdentity(
    long DiffVersionId,
    string BaseSha,
    string StartSha,
    string HeadSha,
    string TargetBranch)
{
    public string ShortHead => HeadSha.Length > 8 ? HeadSha[..8] : HeadSha;
}

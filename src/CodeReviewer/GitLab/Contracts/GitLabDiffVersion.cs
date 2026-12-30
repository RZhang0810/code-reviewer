namespace CodeReviewer.GitLab.Contracts;

/// <summary>One merge request diff version. The newest version has the highest ID.</summary>
public sealed record GitLabDiffVersion
{
    public required long Id { get; init; }
    public string? BaseCommitSha { get; init; }
    public string? StartCommitSha { get; init; }
    public string? HeadCommitSha { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary><c>collected</c> when complete. Other values such as <c>overflow</c> or <c>empty</c> need care.</summary>
    public string? State { get; init; }
}

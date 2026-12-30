namespace CodeReviewer.GitLab.Contracts;

public sealed record GitLabProject
{
    public required long Id { get; init; }
    public required string PathWithNamespace { get; init; }
    public string? DefaultBranch { get; init; }
    public bool OnlyAllowMergeIfPipelineSucceeds { get; init; }
    public bool OnlyAllowMergeIfAllDiscussionsAreResolved { get; init; }

    /// <summary>Null when GitLab does not return it.</summary>
    public bool? AllowMergeOnSkippedPipeline { get; init; }
    public bool Archived { get; init; }

    /// <summary><c>never</c>, <c>always</c>, <c>default_on</c> or <c>default_off</c>.</summary>
    public string? SquashOption { get; init; }

    /// <summary>Null on GitLab editions without merge trains.</summary>
    public bool? MergeTrainsEnabled { get; init; }
}

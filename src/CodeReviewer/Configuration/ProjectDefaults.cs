namespace CodeReviewer.Configuration;

/// <summary>Values used by a project that does not set its own.</summary>
public sealed class ProjectDefaults
{
    /// <summary>Numeric GitLab user IDs allowed to use the bot. Empty means nobody.</summary>
    public List<long> AllowedRequesterIds { get; set; } = [];

    /// <summary>Minimum effective role, for example 40 for Maintainer.</summary>
    public int MinimumAccessLevel { get; set; } = 40;
    public CiPolicy Ci { get; set; } = CiPolicy.Required;
}

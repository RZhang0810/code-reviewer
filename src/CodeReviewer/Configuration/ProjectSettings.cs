namespace CodeReviewer.Configuration;

public sealed class ProjectSettings
{
    public string Instance { get; set; } = string.Empty;
    public long ProjectId { get; set; }

    /// <summary>Short local name used in console output and commands.</summary>
    public string Alias { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;

    /// <summary>Optional extra path segment: <c>/webhooks/gitlab/{routeKey}</c>.</summary>
    public string? RouteKey { get; set; }
    public string AccessTokenRef { get; set; } = string.Empty;

    /// <summary>Reference to the <c>whsec_</c> signing token, or to the shared token for legacy authentication.</summary>
    public string SigningTokenRef { get; set; } = string.Empty;
    public WebhookAuthentication Authentication { get; set; } = WebhookAuthentication.Signed;

    /// <summary>Optional extra mention, such as <c>@reviewer</c>, besides the bot's real username.</summary>
    public string? TextAlias { get; set; }

    /// <summary>Overrides <see cref="ProjectDefaults.AllowedRequesterIds"/> when set.</summary>
    public List<long>? AllowedRequesterIds { get; set; }
    public int? MinimumAccessLevel { get; set; }
    public CiPolicy? Ci { get; set; }

    /// <summary>When true, a skipped .NET build makes a review partial.</summary>
    public bool RequireBuild { get; set; }

    /// <summary>Approve a clean, fully reviewed revision when the other merge checks pass.</summary>
    public bool AutoApprove { get; set; } = true;

    /// <summary>Squash and merge a revision that the bot approved, after a final check of the merge request.</summary>
    public bool AutoMerge { get; set; }

    /// <summary>Delete the source branch with an automatic merge. GitLab keeps protected branches.</summary>
    public bool DeleteSourceBranch { get; set; } = true;

    /// <summary>When true, the bot resolves its own threads after a recheck confirms the fix.</summary>
    public bool ResolveVerifiedFixes { get; set; }

    /// <summary>P2 categories that block, each with the documented policy reason.</summary>
    public Dictionary<string, string> BlockingP2Categories { get; set; } = [];

    /// <summary>Repository paths, checked at the reviewed commit, that hold coding standards.</summary>
    public List<string> StandardsPaths { get; set; } = [];
}

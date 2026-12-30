namespace CodeReviewer.GitLab;

public enum GitLabFailure
{
    /// <summary>The token is missing, invalid, expired or revoked.</summary>
    Unauthorized,
    Forbidden,
    NotFound,

    /// <summary>GitLab rejected the request data, for example an invalid diff position.</summary>
    Invalid,
    Conflict,
    RateLimited,

    /// <summary>A network error or server error on a request that is safe to repeat.</summary>
    Transient,

    /// <summary>A write may or may not have been applied. Look for the result before trying again.</summary>
    Ambiguous,
    Unexpected
}

namespace CodeReviewer.Configuration;

/// <param name="IsReady">True after credentials, bot identity and project access were verified.</param>
/// <param name="Problem">Sanitized reason when not ready.</param>
/// <param name="Retryable">True when activation should be tried again, for example after a network error.</param>
/// <param name="Bot">Verified bot identity.</param>
/// <param name="PathWithNamespace">GitLab path, for display and for building repository URLs from trusted data.</param>
public sealed record ProjectRuntimeState(
    bool IsReady,
    string? Problem,
    bool Retryable,
    BotIdentity? Bot,
    string? PathWithNamespace)
{
    public static ProjectRuntimeState NotActivated { get; } = new(false, "Not activated yet.", true, null, null);
}

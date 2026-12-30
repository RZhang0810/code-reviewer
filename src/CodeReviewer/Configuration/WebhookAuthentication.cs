namespace CodeReviewer.Configuration;

public enum WebhookAuthentication
{
    /// <summary>GitLab's Standard Webhooks HMAC signature.</summary>
    Signed,

    /// <summary>The shared <c>X-Gitlab-Token</c> header. Used only when a project asks for it explicitly.</summary>
    LegacyToken
}

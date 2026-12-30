namespace CodeReviewer.Configuration;

public sealed class WebhookSettings
{
    public int Port { get; set; } = 5187;
    public string Path { get; set; } = "/webhooks/gitlab";
    public long MaxBodyBytes { get; set; } = 5 * 1024 * 1024;
    public int TimestampToleranceSeconds { get; set; } = 300;
}

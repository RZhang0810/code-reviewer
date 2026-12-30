namespace CodeReviewer.Configuration;

/// <summary>How long finished records are kept. Active sessions, findings and baselines live as long as their merge request.</summary>
public sealed class RetentionSettings
{
    public int InboxDays { get; set; } = 30;
    public int JobDays { get; set; } = 180;
    public int EvidenceDays { get; set; } = 14;
}

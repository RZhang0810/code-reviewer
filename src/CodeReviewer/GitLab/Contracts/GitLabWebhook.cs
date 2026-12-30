namespace CodeReviewer.GitLab.Contracts;

/// <summary>Delivery health of a project webhook. It never carries tokens.</summary>
public sealed record GitLabWebhook(long Id, string Url, bool NoteEvents, string? AlertStatus, DateTimeOffset? DisabledUntil);

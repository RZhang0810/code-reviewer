namespace CodeReviewer.Persistence;

/// <summary>How often a project was reviewed, as far as the stored history reaches.</summary>
internal sealed record ProjectActivity(ProjectKey Project, int Reviews, DateTimeOffset LastReviewAt);

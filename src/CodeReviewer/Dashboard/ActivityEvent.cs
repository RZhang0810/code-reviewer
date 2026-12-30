namespace CodeReviewer.Dashboard;

/// <summary>One line of the activity box.</summary>
/// <param name="Project">Null when the event belongs to no project.</param>
/// <param name="Iid">Null when the event belongs to no merge request.</param>
internal sealed record ActivityEvent(DateTimeOffset Time, ActivityKind Kind, string? Project, long? Iid, string Text);

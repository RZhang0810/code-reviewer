namespace CodeReviewer.Menu;

/// <summary>A configured project as the menu shows it.</summary>
/// <param name="Problem">What keeps it from working, or null when it is ready.</param>
internal sealed record ProjectSummary(string Alias, long ProjectId, bool Enabled, string? Problem)
{
    public bool IsReady => Enabled && Problem is null;
}

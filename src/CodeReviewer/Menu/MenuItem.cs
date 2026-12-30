namespace CodeReviewer.Menu;

/// <summary>One choice. The key also selects it directly.</summary>
internal sealed record MenuItem<T>(char Key, string Title, string Description, T Value);

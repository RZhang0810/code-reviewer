namespace CodeReviewer.Hosting;

/// <summary>One sanitized log entry for the console screens.</summary>
/// <param name="Event">Set only for entries that a screen treats differently.</param>
internal sealed record LogLine(DateTimeOffset Time, LogLevel Level, string Text, EventId Event = default);

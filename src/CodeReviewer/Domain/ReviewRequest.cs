namespace CodeReviewer.Domain;

/// <summary>An accepted review command. <see cref="Fresh"/> is set only by an explicit command, never by a model.</summary>
public sealed record ReviewRequest(ReviewDepth Depth, ReviewScope Scope, bool Fresh = false);

namespace CodeReviewer.Domain;

/// <summary>A file left out of a review and why.</summary>
/// <param name="Path">Repository-relative path with forward slashes.</param>
/// <param name="Reason">Short factual reason.</param>
/// <param name="Expected">True for a policy exclusion such as a binary. False counts as a coverage gap.</param>
public sealed record SkippedFile(string Path, string Reason, bool Expected);

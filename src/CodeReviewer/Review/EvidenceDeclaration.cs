namespace CodeReviewer.Review;

/// <summary>A type, function or member that a plain text search found in a source file.</summary>
/// <param name="Line">1-based line of the declaration.</param>
internal sealed record EvidenceDeclaration(string Name, int Line, bool IsType);

namespace CodeReviewer.Commands;

/// <summary>The result of a source inspection for a question.</summary>
/// <param name="Answer">The reviewer's answer, or null when there is none.</param>
/// <param name="Revision">The pinned revision the answer is based on.</param>
/// <param name="Problem">Why there is no answer, in words that can be published.</param>
internal sealed record SourceAnswer(ModelAnswer? Answer, RevisionIdentity? Revision, string? Problem)
{
    public static SourceAnswer Failed(string problem) => new(null, null, problem);
}

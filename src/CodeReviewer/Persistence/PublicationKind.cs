namespace CodeReviewer.Persistence;

public enum PublicationKind
{
    Summary,
    Finding,

    /// <summary>A reply in an existing finding discussion.</summary>
    FindingReply,
    CommandReply
}

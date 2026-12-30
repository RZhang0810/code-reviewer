namespace CodeReviewer.Persistence;

public enum InboxAcceptance
{
    Accepted,
    DuplicateDelivery,

    /// <summary>The same comment was already accepted through another delivery or reconciliation.</summary>
    DuplicateCommand
}

namespace CodeReviewer.Checkout;

/// <summary>Shared use of a pinned checkout. The checkout is not refreshed or removed until every lease is disposed.</summary>
public interface ICheckoutLease : IAsyncDisposable
{
    MergeRequestKey MergeRequest { get; }
    RevisionIdentity Revision { get; }
    CheckoutLayout Layout { get; }
}

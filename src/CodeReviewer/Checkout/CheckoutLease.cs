namespace CodeReviewer.Checkout;

internal sealed class CheckoutLease(
    MergeRequestKey mergeRequest,
    RevisionIdentity revision,
    CheckoutLayout layout,
    CheckoutPass pass) : ICheckoutLease
{
    public MergeRequestKey MergeRequest { get; } = mergeRequest;
    public RevisionIdentity Revision { get; } = revision;
    public CheckoutLayout Layout { get; } = layout;

    public ValueTask DisposeAsync()
    {
        pass.Dispose();
        return ValueTask.CompletedTask;
    }
}

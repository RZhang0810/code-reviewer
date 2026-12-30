using CodeReviewer.Checkout;

namespace CodeReviewer.Review;

/// <summary>A pinned checkout with evidence. Disposing it releases the checkout and leaves the source in place.</summary>
public sealed record PreparedReview(
    ProjectContext Project,
    ReviewJob Job,
    ICheckoutLease Checkout,
    ReviewEvidence Evidence) : IAsyncDisposable
{
    public ValueTask DisposeAsync() => Checkout.DisposeAsync();
}

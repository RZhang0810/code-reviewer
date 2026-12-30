namespace CodeReviewer.Checkout;

/// <summary>The revision a checkout was confirmed at.</summary>
internal sealed record CheckoutPin(RevisionIdentity Revision, DateTimeOffset PinnedAt);

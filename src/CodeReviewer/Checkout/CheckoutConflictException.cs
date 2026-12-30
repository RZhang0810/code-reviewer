namespace CodeReviewer.Checkout;

/// <summary>The checkout has local changes or untracked files that a refresh or removal would lose.</summary>
public sealed class CheckoutConflictException(string message) : Exception(message);

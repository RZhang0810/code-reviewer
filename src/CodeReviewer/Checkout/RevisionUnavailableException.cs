namespace CodeReviewer.Checkout;

/// <summary>The exact commits of a revision could not be fetched or do not match GitLab's data.</summary>
public sealed class RevisionUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);

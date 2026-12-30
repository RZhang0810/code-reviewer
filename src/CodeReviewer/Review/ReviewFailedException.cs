namespace CodeReviewer.Review;

/// <summary>A review cannot continue. The message is sanitized and safe to publish: no local path, session ID or secret.</summary>
/// <param name="message">Publishable reason.</param>
/// <param name="retryable">True when another attempt may succeed.</param>
public sealed class ReviewFailedException(string message, bool retryable, Exception? innerException = null)
    : Exception(message, innerException)
{
    public bool Retryable { get; } = retryable;
}

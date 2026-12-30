namespace CodeReviewer.Checkout;

/// <summary>
/// A Git command failed. The message is redacted but can hold local paths, so it is for the local log only and is
/// always wrapped before it leaves this module.
/// </summary>
internal sealed class GitCommandException(string command, string detail, bool timedOut = false)
    : Exception($"git {command} failed: {detail}")
{
    /// <summary>Redacted text from Git.</summary>
    public string Detail { get; } = detail;
    public bool TimedOut { get; } = timedOut;
}

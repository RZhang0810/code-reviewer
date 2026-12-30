using CodeReviewer.Checkout;
using CodeReviewer.GitLab;
using CodeReviewer.Processes;

namespace CodeReviewer.Review;

/// <summary>Turns a problem during preparation into a publishable reason. Details belong in the local log only.</summary>
internal static class PreparationFailures
{
    /// <summary>True for exceptions that already carry their final meaning.</summary>
    public static bool IsFinal(Exception exception) =>
        exception is ReviewFailedException or ReviewSupersededException or LeaseLostException;

    public static ReviewFailedException Translate(Exception exception)
    {
        (string message, bool retryable) = exception switch
        {
            GitLabException gitLab => DescribeGitLab(gitLab),
            RevisionUnavailableException unavailable => (unavailable.Message, true),
            CheckoutConflictException =>
                ("The local checkout contains changes that must be preserved, so it could not be refreshed. "
                    + "The operator of this reviewer needs to resolve that locally.", false),
            ToolUnavailableException => ("A local tool that is needed to prepare the review is not available.", false),
            IOException or UnauthorizedAccessException => ("The review files could not be written on the reviewer's machine.", true),
            _ => ("The review could not be prepared because of an unexpected local problem.", true)
        };
        return new ReviewFailedException(message, retryable, exception);
    }

    private static (string Message, bool Retryable) DescribeGitLab(GitLabException exception) => exception.Failure switch
    {
        GitLabFailure.Unauthorized or GitLabFailure.Forbidden =>
            ("GitLab refused access to data that is needed to prepare the review.", false),
        GitLabFailure.NotFound => ("GitLab no longer returns data that is needed to prepare the review.", false),
        _ when exception.IsTransient => ("GitLab was temporarily unavailable while the review was prepared.", true),
        _ => ("GitLab returned an unexpected response while the review was prepared.", false)
    };
}

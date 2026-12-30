using CodeReviewer.Checkout;
using CodeReviewer.Secrets;

namespace CodeReviewer.Review;

/// <summary>Refuses model results when the pinned source changed while the models were working.</summary>
internal sealed class CheckoutGuard(ICheckoutManager checkouts, ISecretRedactor redactor, ILogger<CheckoutGuard> logger)
{
    public async Task EnsureUnchangedAsync(ReviewContext context, CancellationToken cancellationToken)
    {
        string? changes = await checkouts.FindChangesAsync(context.Checkout, cancellationToken);
        if (changes is null)
        {
            return;
        }

        logger.LogError(
            "{Project} !{Iid}: the checkout {Directory} no longer matches the pinned commit. The files were kept. {Changes}",
            context.Project.Alias,
            context.MergeRequest.Iid,
            context.Checkout.Layout.SourceDirectory,
            redactor.Summarize(changes, 1000));
        throw new ReviewFailedException(
            "The pinned source changed while the models were working, so their results were not accepted. "
            + "The changed files were kept on the review machine for inspection.",
            retryable: false);
    }
}

namespace CodeReviewer.Commands;

/// <summary>The result of the admission rules for one review request.</summary>
/// <param name="Accepted">True when the review should be scheduled.</param>
/// <param name="Purpose">Stable reply purpose when the request is declined.</param>
/// <param name="Reason">Local reason when the request is declined. It holds no untrusted text.</param>
/// <param name="Reply">Markdown reply when the request is declined.</param>
internal sealed record AdmissionDecision(bool Accepted, string Purpose, string Reason, string Reply)
{
    public static AdmissionDecision Accept { get; } = new(true, string.Empty, string.Empty, string.Empty);

    public static AdmissionDecision Decline(string purpose, string reason, string reply) =>
        new(false, purpose, reason, reply);
}

namespace CodeReviewer.Checkout;

/// <summary>Stable directories of one merge request.</summary>
/// <param name="LaunchDirectory">Agents start here. It is not a Git repository and stays after the merge request closes.</param>
/// <param name="SourceDirectory">The pinned checkout, always <c>source</c> under the launch directory.</param>
/// <param name="EvidenceDirectory">Per-job evidence files, always <c>evidence</c> under the launch directory.</param>
public sealed record CheckoutLayout(string LaunchDirectory, string SourceDirectory, string EvidenceDirectory);

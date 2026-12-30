namespace CodeReviewer.Checkout;

/// <summary>One line inside a diff hunk. Both numbers are set for context, only one for an added or removed line.</summary>
public sealed record DiffLine(int? OldLine, int? NewLine);

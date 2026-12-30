namespace CodeReviewer.Domain;

/// <summary>The outcome of re-evaluating one earlier finding against the current revision.</summary>
public sealed record RecheckResult(string IssueId, RecheckVerdict Verdict, string Evidence);

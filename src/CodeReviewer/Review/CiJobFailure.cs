namespace CodeReviewer.Review;

/// <summary>Redacted, untrusted evidence from one failed CI job. A null log tail means it was unavailable.</summary>
internal sealed record CiJobFailure(string Name, string? Stage, string? FailureReason, string? LogTail);

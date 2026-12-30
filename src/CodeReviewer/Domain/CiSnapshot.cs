namespace CodeReviewer.Domain;

/// <summary>Pipeline evidence matched to one revision.</summary>
public sealed record CiSnapshot(
    CiState State,
    string Detail,
    long? PipelineId,
    string? PipelineUrl,
    IReadOnlyList<string> FailedJobs);

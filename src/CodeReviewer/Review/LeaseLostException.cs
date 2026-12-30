namespace CodeReviewer.Review;

/// <summary>Another worker owns the job now. Stop without changing or publishing anything.</summary>
public sealed class LeaseLostException(Guid jobId) : Exception($"The lease for job {jobId:N} was lost.");

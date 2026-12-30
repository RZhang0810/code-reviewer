namespace CodeReviewer.Review;

/// <summary>The merge request behind an active review, for the local console only. The texts passed the redactor.</summary>
internal sealed record ReviewSubject(
    string Title,
    string SourceBranch,
    string TargetBranch,
    int Files,
    int AddedLines,
    int RemovedLines);

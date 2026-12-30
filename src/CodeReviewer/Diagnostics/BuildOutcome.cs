namespace CodeReviewer.Diagnostics;

internal enum BuildOutcome
{
    Succeeded,

    /// <summary>The source has errors.</summary>
    Failed,

    /// <summary>The container could not build this source, so the result says nothing about it.</summary>
    Unavailable
}

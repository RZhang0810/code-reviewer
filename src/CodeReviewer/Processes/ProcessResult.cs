namespace CodeReviewer.Processes;

/// <summary>The outcome of a finished process. Output is raw and must be redacted before it is logged or stored.</summary>
public sealed record ProcessResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut,
    bool OutputTruncated,
    TimeSpan Duration)
{
    public bool Succeeded => ExitCode == 0 && !TimedOut;
}

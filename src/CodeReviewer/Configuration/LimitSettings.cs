namespace CodeReviewer.Configuration;

public sealed class LimitSettings
{
    public int ConcurrentReviews { get; set; } = 3;

    /// <summary>Global process limit. With at least two slots, one is reserved for dispatchers.</summary>
    public int ConcurrentModelProcesses { get; set; } = 4;
    public int ReconcileIntervalSeconds { get; set; } = 300;
    public int GeneralTurnMinutes { get; set; } = 30;
    public int InDepthTurnMinutes { get; set; } = 60;
    public int DispatchTurnMinutes { get; set; } = 5;

    /// <summary>General job lifetime across retries. Unfinished jobs get a new lifetime on host startup.</summary>
    public int GeneralJobMinutes { get; set; } = 240;

    /// <summary>In-depth job lifetime, renewed on startup like <see cref="GeneralJobMinutes"/>.</summary>
    public int InDepthJobMinutes { get; set; } = 480;
    public int JobLeaseSeconds { get; set; } = 120;

    /// <summary>Maximum starts of one job, counting attempts across host restarts.</summary>
    public int MaxJobAttempts { get; set; } = 3;

    /// <summary>Most automatic replacements after new commits displace an active review.</summary>
    public int MaxReplacements { get; set; } = 3;

    /// <summary>Most follow-up batches of findings requested from one reviewer.</summary>
    public int MaxContinuationBatches { get; set; } = 4;
    public int GitTimeoutMinutes { get; set; } = 15;
    public int BuildTimeoutMinutes { get; set; } = 15;
    public int MaxProcessOutputMegabytes { get; set; } = 64;
    public int GitLabRequestTimeoutSeconds { get; set; } = 60;
    public int MaxGitLabReadAttempts { get; set; } = 5;
}

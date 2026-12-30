namespace CodeReviewer.Tunnel;

public enum TunnelStatus
{
    Disabled,
    Starting,
    Online,

    /// <summary>Another tunnel process is running, so this application did not start one.</summary>
    ExternalTunnelRunning,
    Failed
}

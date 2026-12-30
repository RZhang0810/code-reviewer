namespace CodeReviewer.Tunnel;

/// <summary>Current tunnel state for the dashboard.</summary>
public interface ITunnelStatus
{
    TunnelStatus Status { get; }
}

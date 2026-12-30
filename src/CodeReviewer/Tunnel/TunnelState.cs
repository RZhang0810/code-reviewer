namespace CodeReviewer.Tunnel;

/// <summary>Status and problem as one value, so readers never see a mix of two updates.</summary>
internal sealed record TunnelState(TunnelStatus Status, string? Problem);

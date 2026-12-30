namespace CodeReviewer.Common;

/// <summary>Identifies this process run as a lease owner.</summary>
public sealed class HostIdentity
{
    public string LeaseOwner { get; } = $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}";
}

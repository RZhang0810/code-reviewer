namespace CodeReviewer.Hosting;

/// <summary>A process that listens on a TCP port. The values are null when Windows does not reveal them.</summary>
internal sealed record PortListener(int? ProcessId, string? ProcessName)
{
    public override string ToString() => (ProcessId, ProcessName) switch
    {
        (int id, string name) => $"{name} (process {id})",
        (int id, null) => $"process {id}",
        _ => "an unknown process"
    };
}

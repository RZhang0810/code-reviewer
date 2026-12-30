using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;

namespace CodeReviewer.Hosting;

/// <summary>Finds the processes that already listen on a port.</summary>
internal static class PortInspector
{
    /// <summary>
    /// Looks at every local address. Windows lets one program bind 127.0.0.1 while another listens on all addresses, so
    /// a successful bind does not show that the port is free.
    /// </summary>
    public static IReadOnlyList<PortListener> FindListeners(int port)
    {
        List<PortListener> listeners = TcpListenerTable.FindProcessIds(port)
            .Select(id => new PortListener(id, FindProcessName(id)))
            .ToList();
        if (listeners.Count == 0 && IsListening(port))
        {
            listeners.Add(new PortListener(null, null));
        }

        return listeners;
    }

    private static bool IsListening(int port) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(endpoint => endpoint.Port == port);

    private static string? FindProcessName(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // The process ended in the meantime, or it belongs to an account that cannot be inspected.
            return null;
        }
    }
}

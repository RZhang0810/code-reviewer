using System.Diagnostics;

namespace CodeReviewer.Tunnel;

/// <summary>Finds ngrok agents on this computer. It only looks and never stops one.</summary>
internal static class NgrokProcesses
{
    public static IReadOnlyList<int> FindIds()
    {
        List<int> ids = [];
        foreach (Process process in Process.GetProcessesByName("ngrok"))
        {
            using (process)
            {
                ids.Add(process.Id);
            }
        }

        return ids;
    }
}

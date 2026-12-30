using System.Text;
using Microsoft.Extensions.Hosting.WindowsServices;

namespace CodeReviewer.Terminal;

/// <summary>Tells whether a person is at the console and prepares it for the screens.</summary>
internal static class InteractiveTerminal
{
    /// <summary>False for a service and whenever input or output is redirected, where plain lines are more useful.</summary>
    public static bool IsAvailable =>
        !WindowsServiceHelpers.IsWindowsService()
        && Environment.UserInteractive
        && !Console.IsInputRedirected
        && !Console.IsOutputRedirected;

    /// <summary>Call this before the first output, because the capabilities are detected only once.</summary>
    public static void Prepare()
    {
        if (!IsAvailable)
        {
            return;
        }

        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch (IOException)
        {
            // The console keeps its own code page and the plain symbols are used.
        }
    }
}

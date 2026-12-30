namespace CodeReviewer.Terminal;

/// <summary>Reads keys without echoing them.</summary>
internal static class ConsoleKeys
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);

    /// <summary>Polls, because a blocked <see cref="Console.ReadKey(bool)"/> does not return after Ctrl+C.</summary>
    public static ConsoleKeyInfo Wait(CancellationToken cancellationToken)
    {
        while (!Console.KeyAvailable)
        {
            cancellationToken.WaitHandle.WaitOne(PollInterval);
            cancellationToken.ThrowIfCancellationRequested();
        }

        return Console.ReadKey(intercept: true);
    }

    public static bool TryRead(out ConsoleKeyInfo key)
    {
        key = default;
        if (!Console.KeyAvailable)
        {
            return false;
        }

        key = Console.ReadKey(intercept: true);
        return true;
    }

    /// <summary>Drops keys that were pressed earlier or pasted, so they cannot answer the next question.</summary>
    public static void DiscardPending()
    {
        while (Console.KeyAvailable)
        {
            Console.ReadKey(intercept: true);
        }
    }
}

namespace CodeReviewer.Tunnel;

internal enum NgrokFailureKind
{
    /// <summary>Another agent already serves the domain or uses the account's only session.</summary>
    RunningElsewhere,

    /// <summary>Trying again does not help until somebody changes a setting or the ngrok account.</summary>
    Permanent
}

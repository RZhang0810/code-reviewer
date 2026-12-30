namespace CodeReviewer.Hosting;

/// <summary>What the console shows while the reviewer runs.</summary>
internal enum HostDisplay
{
    /// <summary>The live overview. It needs an interactive console.</summary>
    Dashboard,

    /// <summary>One line for each log entry.</summary>
    Lines,

    /// <summary>Log lines with details and stack traces.</summary>
    VerboseLines
}

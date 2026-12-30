namespace CodeReviewer.Processes;

/// <summary>A child process to run without a shell.</summary>
public sealed record ProcessRequest
{
    /// <summary>Absolute path of a trusted executable.</summary>
    public required string FileName { get; init; }

    /// <summary>Passed one by one through <c>ArgumentList</c>. Never put a secret here.</summary>
    public required IReadOnlyList<string> Arguments { get; init; }
    public required string WorkingDirectory { get; init; }

    /// <summary>Changes to the sanitized base environment. A null value removes the variable.</summary>
    public IReadOnlyDictionary<string, string?> Environment { get; init; } = new Dictionary<string, string?>();

    /// <summary>UTF-8 text written to standard input, which is then closed. Null closes it immediately.</summary>
    public string? StandardInput { get; init; }
    public required TimeSpan Timeout { get; init; }

    /// <summary>Byte limit per stream, including lines sent to the callback. Further output is drained and dropped.</summary>
    public long MaxOutputBytes { get; init; } = 16 * 1024 * 1024;

    /// <summary>Called for each complete standard output line, in order, while the process runs.</summary>
    public Action<string>? OnOutputLine { get; init; }

    /// <summary>Set to false when <see cref="OnOutputLine"/> consumes the output and keeping a copy would waste memory.</summary>
    public bool CaptureOutput { get; init; } = true;

    /// <summary>Set to false to drain standard error without retaining it for a result.</summary>
    public bool CaptureError { get; init; } = true;
}

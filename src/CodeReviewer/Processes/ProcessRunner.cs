using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using CodeReviewer.Secrets;

namespace CodeReviewer.Processes;

/// <summary>Starts trusted executables directly, without a shell or a window.</summary>
internal sealed class ProcessRunner(KnownSecrets knownSecrets, TimeProvider timeProvider, ILogger<ProcessRunner> logger)
    : IProcessRunner
{
    private const string OwnVariablePrefix = "CODE_REVIEWER_";
    private const int FileNameTooLong = 206;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Timeout <= TimeSpan.Zero && request.Timeout != Timeout.InfiniteTimeSpan)
        {
            // The caller's deadline has already passed, which is an ordinary timeout.
            return new ProcessResult(-1, string.Empty, string.Empty, TimedOut: true, OutputTruncated: false, TimeSpan.Zero);
        }

        await using ManagedProcess process = Launch(request);
        ProcessResult result = await process.WaitForResultAsync(cancellationToken);
        logger.LogDebug(
            "{Tool} (process {ProcessId}) ended with exit code {ExitCode} after {Duration:hh\\:mm\\:ss\\.fff}. Timed out: {TimedOut}.",
            GetToolName(request),
            process.ProcessId,
            result.ExitCode,
            result.Duration,
            result.TimedOut);
        return result;
    }

    public IRunningProcess Start(ProcessRequest request)
    {
        if (request.Timeout <= TimeSpan.Zero && request.Timeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "The timeout must be positive or infinite.");
        }

        return Launch(request);
    }

    private ManagedProcess Launch(ProcessRequest request)
    {
        string tool = GetToolName(request);
        EnsureCanStart(request, tool);
        try
        {
            return ManagedProcess.Start(CreateStartInfo(request), request, timeProvider);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode != FileNameTooLong)
        {
            throw new ToolUnavailableException(tool, $"{tool} could not be started (Windows error {exception.NativeErrorCode}).");
        }
    }

    private static void EnsureCanStart(ProcessRequest request, string tool)
    {
        if (!Path.IsPathFullyQualified(request.FileName))
        {
            throw new ArgumentException("The executable path must be absolute.", nameof(request));
        }

        // Windows runs batch files through cmd.exe, which would interpret the arguments.
        if (!Path.GetExtension(request.FileName).Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new ToolUnavailableException(tool, $"{tool} is not an .exe file and cannot run without a shell.");
        }

        if (!File.Exists(request.FileName))
        {
            throw new ToolUnavailableException(tool, $"{tool} no longer exists at its expected location.");
        }

        if (!Directory.Exists(request.WorkingDirectory))
        {
            throw new DirectoryNotFoundException($"The working directory for {tool} does not exist.");
        }
    }

    private ProcessStartInfo CreateStartInfo(ProcessRequest request)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = request.FileName,
            WorkingDirectory = request.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8
        };
        foreach (string argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        ApplyEnvironment(startInfo.Environment, request.Environment);
        return startInfo;
    }

    private void ApplyEnvironment(
        IDictionary<string, string?> environment,
        IReadOnlyDictionary<string, string?> changes)
    {
        foreach ((string name, string? value) in environment.ToArray())
        {
            if (name.StartsWith(OwnVariablePrefix, StringComparison.OrdinalIgnoreCase)
                || (value is not null && knownSecrets.Contains(value)))
            {
                environment.Remove(name);
            }
        }

        foreach ((string name, string? value) in changes)
        {
            if (value is null)
            {
                environment.Remove(name);
            }
            else
            {
                environment[name] = value;
            }
        }
    }

    private static string GetToolName(ProcessRequest request) => Path.GetFileNameWithoutExtension(request.FileName);
}

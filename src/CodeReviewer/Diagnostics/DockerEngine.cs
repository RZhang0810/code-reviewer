using System.Globalization;
using CodeReviewer.Processes;
using CodeReviewer.Secrets;

namespace CodeReviewer.Diagnostics;

/// <summary>Calls the local Docker command line. It never starts Docker and never pulls an image.</summary>
internal sealed class DockerEngine(
    IProcessRunner processes,
    IToolLocator tools,
    ReviewerSettings settings,
    ISecretRedactor redactor,
    ILogger<DockerEngine> logger)
{
    /// <summary>Marks every build container, so leftovers of a crash can be found.</summary>
    public const string BuildLabel = "code-reviewer=build";

    private const int RemoveAttempts = 3;
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RemoveTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RemoveRetryDelay = TimeSpan.FromSeconds(2);

    /// <summary>Checks that Docker answers, runs Linux containers and already has the SDK image.</summary>
    public async Task<DockerStatus> InspectAsync(CancellationToken cancellationToken)
    {
        string image = settings.Build.DotNetImage;
        if (string.IsNullOrWhiteSpace(image) || image.StartsWith('-') || image.Any(char.IsWhiteSpace))
        {
            return DockerStatus.Unusable("The setting Build.DotNetImage is not a valid image name.");
        }

        try
        {
            ProcessResult info = await RunAsync(
                ["info", "--format", "{{.OSType}} {{.NCPU}} {{.MemTotal}}"],
                QueryTimeout,
                cancellationToken);
            DockerStatus status = ReadInfo(info);
            if (!status.Usable)
            {
                return status;
            }

            ProcessResult inspected = await RunAsync(
                ["image", "inspect", "--format", "{{.Os}}", image],
                QueryTimeout,
                cancellationToken);
            return CheckImage(inspected) ?? status;
        }
        catch (ToolUnavailableException)
        {
            return DockerStatus.Unusable("The Docker command line is not installed.");
        }
    }

    /// <summary>Runs one Docker command. Output lines go to <paramref name="onOutputLine"/> when it is given.</summary>
    public async Task<ProcessResult> RunAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        Action<string>? onOutputLine = null)
    {
        ResolvedTool docker = tools.Locate("docker");
        ProcessRequest request = new()
        {
            FileName = docker.FileName,
            Arguments = [.. docker.PrefixArguments, .. arguments],
            WorkingDirectory = AppContext.BaseDirectory,
            Environment = new Dictionary<string, string?> { ["DOCKER_CLI_HINTS"] = "false" },
            Timeout = timeout,
            MaxOutputBytes = settings.Limits.MaxProcessOutputMegabytes * 1024L * 1024L,
            OnOutputLine = onOutputLine,
            CaptureOutput = onOutputLine is null
        };
        return await processes.RunAsync(request, cancellationToken);
    }

    /// <summary>
    /// Removes one container, running or not. Ending the Docker command line does not stop its container, so this runs
    /// even after cancellation. It never throws.
    /// </summary>
    /// <param name="mayStillAppear">
    /// True when the run was interrupted. Docker may then still be creating the container, so a missing one is checked
    /// again.
    /// </param>
    public async Task RemoveContainerAsync(string name, bool mayStillAppear)
    {
        try
        {
            for (int attempt = 1; attempt <= RemoveAttempts; attempt++)
            {
                ProcessResult result = await RunAsync(
                    ["rm", "--force", "--volumes", name],
                    RemoveTimeout,
                    CancellationToken.None);
                bool removed = result.StandardOutput.Contains(name, StringComparison.Ordinal);
                if (removed || !mayStillAppear)
                {
                    return;
                }

                if (attempt < RemoveAttempts)
                {
                    await Task.Delay(RemoveRetryDelay);
                }
            }

            logger.LogInformation("The interrupted build container {Container} was not found.", name);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                "Could not remove the build container {Container}: {Error}",
                name,
                redactor.Summarize(exception.Message));
        }
    }

    /// <summary>Removes build containers that an earlier process left behind. Only call it while no build runs.</summary>
    /// <returns>False when Docker did not confirm that none are left.</returns>
    internal async Task<bool> RemoveLeftoverContainersAsync(CancellationToken cancellationToken)
    {
        ProcessResult listed = await RunAsync(
            ["ps", "--all", "--quiet", "--no-trunc", "--filter", $"label={BuildLabel}"],
            QueryTimeout,
            cancellationToken);
        if (!listed.Succeeded)
        {
            LogFailure("list leftover build containers", listed);
            return false;
        }

        string[] ids = listed.StandardOutput.Split(
            ['\r', '\n'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (ids.Length == 0)
        {
            return true;
        }

        ProcessResult removed = await RunAsync(
            ["rm", "--force", "--volumes", .. ids],
            RemoveTimeout,
            cancellationToken);
        if (!removed.Succeeded)
        {
            LogFailure("remove leftover build containers", removed);
            return false;
        }

        logger.LogInformation("Removed {Count} leftover build containers.", ids.Length);
        return true;
    }

    private DockerStatus ReadInfo(ProcessResult result)
    {
        if (result.TimedOut)
        {
            return DockerStatus.Unusable("Docker did not answer in time.");
        }

        string[] values = result.StandardOutput.Split(
            (char[]?)null,
            StringSplitOptions.RemoveEmptyEntries);
        if (!result.Succeeded || values.Length != 3)
        {
            LogFailure("reach the Docker engine", result);
            return DockerStatus.Unusable("Docker is not running.");
        }

        if (!values[0].Equals("linux", StringComparison.OrdinalIgnoreCase))
        {
            return DockerStatus.Unusable("Docker is set to Windows containers, and builds need Linux containers.");
        }

        _ = int.TryParse(values[1], NumberStyles.None, CultureInfo.InvariantCulture, out int cpus);
        _ = long.TryParse(values[2], NumberStyles.None, CultureInfo.InvariantCulture, out long memoryBytes);
        return new DockerStatus(null, cpus, memoryBytes / (1024 * 1024));
    }

    private DockerStatus? CheckImage(ProcessResult result)
    {
        if (!result.Succeeded)
        {
            LogFailure("find the .NET SDK image", result);
            return DockerStatus.Unusable("The configured .NET SDK image is not available locally.");
        }

        return result.StandardOutput.Trim().Equals("linux", StringComparison.OrdinalIgnoreCase)
            ? null
            : DockerStatus.Unusable("The configured .NET SDK image is not a Linux image.");
    }

    public void LogFailure(string action, ProcessResult result) =>
        logger.LogInformation(
            "Docker could not {Action} (exit code {ExitCode}): {Error}",
            action,
            result.ExitCode,
            redactor.Summarize(result.StandardError));
}

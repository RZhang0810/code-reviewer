using System.Diagnostics;
using System.Globalization;
using CodeReviewer.Checkout;
using CodeReviewer.Processes;

namespace CodeReviewer.Diagnostics;

/// <summary>
/// Builds one exported commit in a throwaway container without a network, credentials, host environment or write access
/// to the host. The embedded script copies the source to memory, restores from the read-only package cache and compiles.
/// </summary>
internal sealed class BuildContainer(
    DockerEngine docker,
    SourceArchive archive,
    ReviewerSettings settings,
    ILogger<BuildContainer> logger)
{
    /// <summary>Where the script puts the writable copy of the source.</summary>
    public const string SourceCopy = "/work/source";
    public const string PackageCacheMount = "/nuget-cache";

    private const string SourceMount = "/source";
    private const string InputMount = "/input";

    // The unprivileged "app" account of the official images. The number works in any image, because nothing on the
    // read-only root needs to belong to it.
    private const string ContainerUser = "1654:1654";
    private const int ProcessLimit = 4096;
    private const int MinimumMemoryMegabytes = 1024;

    private const int BuildFailed = 12;
    private const int SourceCopyFailed = 20;
    private const int SdkUnusable = 21;
    private const int DockerFailed = 125;
    private const int Killed = 137;

    // Docker adds proxy settings from the user's Docker configuration unless they are set. They can hold credentials.
    private static readonly string[] ProxyVariables =
    [
        "HTTP_PROXY", "HTTPS_PROXY", "FTP_PROXY", "NO_PROXY", "ALL_PROXY",
        "http_proxy", "https_proxy", "ftp_proxy", "no_proxy", "all_proxy"
    ];

    /// <summary>Returns the full path of the host's package cache, or an empty string when it is not configured.</summary>
    public static string ResolvePackageCache(BuildSettings build) =>
        string.IsNullOrWhiteSpace(build.NuGetPackagesDirectory)
            ? string.Empty
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(build.NuGetPackagesDirectory));

    public async Task<BuildResult> BuildAsync(
        DiagnosticsWorkspace workspace,
        string sha,
        IReadOnlyList<string> targets,
        DockerStatus host,
        CancellationToken cancellationToken)
    {
        Stopwatch timer = Stopwatch.StartNew();
        IReadOnlyList<string> files = await workspace.ListFilesAsync(sha, cancellationToken);
        string input = workspace.CreateDirectory("input");
        bool archived = await archive.TryWriteAsync(workspace.Lease, sha, files, input, cancellationToken);
        string? source = archived ? null : await workspace.ExportAsync(sha, cancellationToken);
        await WriteInputAsync(input, targets, cancellationToken);

        logger.LogInformation(
            "Building {TargetCount} targets of {MergeRequest} at {Commit}. Prepared {Format} input in {ExportMs} ms.",
            targets.Count,
            workspace.MergeRequest,
            sha,
            archived ? "tar" : "directory",
            timer.ElapsedMilliseconds);
        BuildOutputParser output = new();
        ProcessResult result = await RunContainerAsync(source, input, host, output, cancellationToken);
        logger.LogInformation(
            "The build of {MergeRequest} at {Commit} ended with code {ExitCode} after {TotalMs} ms. "
            + "Container startup {StartupMs} ms, source transfer {SourceMs} ms, SDK setup {SdkMs} ms, "
            + "restore and compile {BuildMs} ms, shutdown {ShutdownMs} ms.",
            workspace.MergeRequest,
            sha,
            result.ExitCode,
            timer.ElapsedMilliseconds,
            output.StartedMs,
            output.SourceReadyMs - output.StartedMs,
            output.BuildingMs - output.SourceReadyMs,
            output.FinishedMs - output.BuildingMs,
            output.ShutdownMs);
        return Interpret(result, output, new RepositoryFiles(files));
    }

    private static async Task WriteInputAsync(
        string input,
        IReadOnlyList<string> targets,
        CancellationToken cancellationToken)
    {
        await EmbeddedScript.WriteAsync("build.sh", Path.Combine(input, "build.sh"), cancellationToken);
        await EmbeddedScript.WriteAsync("offline-nuget.config", Path.Combine(input, "NuGet.config"), cancellationToken);

        // Target names come from the merge request, so they go through a file and never through a command line.
        string lines = string.Concat(targets.Select(target => target + "\n"));
        await File.WriteAllTextAsync(Path.Combine(input, "targets.txt"), lines, cancellationToken);
    }

    private async Task<ProcessResult> RunContainerAsync(
        string? source,
        string input,
        DockerStatus host,
        BuildOutputParser output,
        CancellationToken cancellationToken)
    {
        string name = $"code-reviewer-build-{Guid.NewGuid():N}";
        ProcessResult? result = null;
        try
        {
            result = await docker.RunAsync(
                CreateArguments(name, source, input, host),
                TimeSpan.FromMinutes(settings.Limits.BuildTimeoutMinutes),
                cancellationToken,
                output.ReadLine);
            return result;
        }
        finally
        {
            // --rm handles normal exits. A disconnected or interrupted CLI can leave the container running.
            if (result is not { TimedOut: false, ExitCode: 0 or BuildFailed or SourceCopyFailed or SdkUnusable })
            {
                await docker.RemoveContainerAsync(name, mayStillAppear: result is null || result.TimedOut);
            }
        }
    }

    private List<string> CreateArguments(string name, string? source, string input, DockerStatus host)
    {
        BuildSettings build = settings.Build;
        double cpus = Math.Clamp(build.Cpus, 0.5, Math.Max(1, host.Cpus));
        long memory = Math.Max(MinimumMemoryMegabytes, build.MemoryMegabytes);
        if (host.MemoryMegabytes > 0)
        {
            memory = Math.Min(memory, host.MemoryMegabytes);
        }

        List<string> arguments =
        [
            "run",
            "--rm",
            "--pull=never",
            $"--name={name}",
            $"--label={DockerEngine.BuildLabel}",
            "--log-driver=none",
            "--network=none",
            "--read-only",
            $"--user={ContainerUser}",
            "--cap-drop=ALL",
            "--security-opt=no-new-privileges",
            $"--pids-limit={ProcessLimit}",
            $"--cpus={cpus.ToString("0.##", CultureInfo.InvariantCulture)}",
            $"--memory={memory}m",
            $"--memory-swap={memory}m",

            // Temporary file systems count towards the memory limit, so their sizes leave room for the compiler.
            $"--tmpfs=/tmp:rw,exec,nosuid,nodev,mode=1777,size={memory / 8}m",
            $"--tmpfs=/work:rw,exec,nosuid,nodev,mode=1777,size={memory / 2}m",
            $"--mount={CreateReadOnlyMount(input, InputMount)}",
            $"--mount={CreateReadOnlyMount(ResolvePackageCache(build), PackageCacheMount)}"
        ];
        if (source is not null)
        {
            arguments.Add($"--mount={CreateReadOnlyMount(source, SourceMount)}");
        }

        arguments.AddRange(ProxyVariables.Select(variable => $"--env={variable}="));
        arguments.AddRange(
        [
            "--workdir=/work",
            "--entrypoint=/bin/sh",
            host.ImageId,
            $"{InputMount}/build.sh",
            Math.Ceiling(cpus).ToString("0", CultureInfo.InvariantCulture)
        ]);
        return arguments;
    }

    /// <summary>Docker reads the value as one CSV record, so a path with a comma must be a quoted field.</summary>
    private static string CreateReadOnlyMount(string source, string target)
    {
        string field = $"source={source}";
        string escaped = field.AsSpan().IndexOfAny(',', '"') < 0
            ? field
            : $"\"{field.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        return $"type=bind,{escaped},target={target},readonly";
    }

    private BuildResult Interpret(ProcessResult result, BuildOutputParser output, RepositoryFiles files)
    {
        if (result.TimedOut)
        {
            return BuildResult.Unavailable(
                $"The build did not finish within {settings.Limits.BuildTimeoutMinutes} minutes.");
        }

        List<(BuildDiagnostic Diagnostic, BuildLimit Limit)> limits = [];
        List<BuildDiagnostic> findings = [];
        foreach (BuildDiagnostic diagnostic in output.Diagnostics)
        {
            BuildLimit? limit = BuildLimits.Classify(diagnostic, files);
            if (limit is null)
            {
                findings.Add(diagnostic);
            }
            else
            {
                limits.Add((diagnostic, limit.Value));
            }
        }

        // The SDK resolver emits code-less error lines for the same project before MSB4236 stops evaluation.
        HashSet<string> unresolved = limits
            .Where(item => item.Limit == BuildLimit.MissingSdk && item.Diagnostic.IsError)
            .Select(item => item.Diagnostic.Path)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        findings.RemoveAll(diagnostic => diagnostic.IsError
            && diagnostic.Code == BuildOutputParser.UnspecifiedCode
            && diagnostic.Path is not null
            && unresolved.Contains(diagnostic.Path));

        bool allRead = !output.Truncated && !result.OutputTruncated;
        return result.ExitCode switch
        {
            0 when output.OutOfSpace || limits.Any(CausesFalseErrors) =>
                InterpretFailure(output, findings, limits, complete: false),
            0 => new BuildResult(BuildOutcome.Succeeded, findings, null, allRead && limits.Count == 0),
            BuildFailed => InterpretFailure(output, findings, limits, allRead),
            SourceCopyFailed => BuildResult.Unavailable(
                "The source could not be unpacked. Check tar in the SDK image and temporary space (Build.MemoryMegabytes)."),
            SdkUnusable => BuildResult.Unavailable(
                "The configured image has no usable .NET SDK, or not the version that global.json asks for."),
            DockerFailed => ReportDockerFailure(result),
            Killed => BuildResult.Unavailable(
                "The build container was stopped, most likely because it ran out of memory (setting Build.MemoryMegabytes)."),
            _ => BuildResult.Unavailable($"The build container ended unexpectedly with code {result.ExitCode}.")
        };
    }

    private static BuildResult InterpretFailure(
        BuildOutputParser output,
        List<BuildDiagnostic> findings,
        List<(BuildDiagnostic Diagnostic, BuildLimit Limit)> limits,
        bool complete)
    {
        if (output.OutOfSpace)
        {
            return BuildResult.Unavailable(
                "The build ran out of temporary space in the container (setting Build.MemoryMegabytes).");
        }

        List<(BuildDiagnostic Diagnostic, BuildLimit Limit)> misleading = limits.Where(CausesFalseErrors).ToList();
        if (misleading.Count > 0)
        {
            return BuildResult.Unavailable(BuildLimits.Describe(misleading));
        }

        List<(BuildDiagnostic Diagnostic, BuildLimit Limit)> blocking =
            limits.Where(item => item.Diagnostic.IsError).ToList();
        if (findings.Any(finding => finding.IsError))
        {
            string? omitted = blocking.Count > 0 ? BuildLimits.Describe(blocking) : null;
            bool restoreError = findings.Any(diagnostic =>
                diagnostic.IsError && diagnostic.Code.StartsWith("NU", StringComparison.OrdinalIgnoreCase));
            return new BuildResult(BuildOutcome.Failed, findings, omitted, complete && !restoreError && blocking.Count == 0);
        }

        return BuildResult.Unavailable(blocking.Count > 0
            ? BuildLimits.Describe(blocking)
            : "The build failed without an error message that could be recognized.");
    }

    /// <summary>
    /// A project that was not found because of its letter case, or a package replaced by another cached version, leads
    /// to compiler errors that say nothing about the source.
    /// </summary>
    private static bool CausesFalseErrors((BuildDiagnostic Diagnostic, BuildLimit Limit) item) =>
        item.Limit == BuildLimit.PathCase
        || (item.Limit == BuildLimit.MissingPackage && !item.Diagnostic.IsError);

    private BuildResult ReportDockerFailure(ProcessResult result)
    {
        docker.LogFailure("start the build container", result);
        return BuildResult.Unavailable("Docker could not start the build container. The reviewer's log has the details.");
    }
}

using System.Globalization;
using CodeReviewer.Processes;
using CodeReviewer.Secrets;

namespace CodeReviewer.Checkout;

/// <summary>Runs hardened Git commands and turns failures into redacted exceptions.</summary>
internal sealed class GitRunner(
    IProcessRunner processes,
    IToolLocator tools,
    ReviewerSettings settings,
    AppPaths paths,
    ISecretRedactor redactor)
{
    private const int MaxErrorLength = 1000;

    // The checkout is also opened by people. These values keep their Git from converting what was checked out byte for
    // byte, and from pruning commits that a review still needs.
    private const string RepositoryConfiguration =
        "[core]\n\tautocrlf = false\n\teol = lf\n\tlongpaths = true\n\tsymlinks = false\n\tfsmonitor = false\n"
        + "[gc]\n\tauto = 0\n";

    private readonly GitIsolation _isolation = new(paths);

    /// <summary>
    /// Runs a command and returns its result. Throws <see cref="GitCommandException"/> on an unexpected exit code, a
    /// timeout or truncated output.
    /// </summary>
    public Task<ProcessResult> RunAsync(GitCommand command, CancellationToken cancellationToken)
    {
        string workTree = command.WorkTree ?? command.Repository.Directory;
        List<string> arguments =
        [
            "--no-pager",
            $"--git-dir={command.Repository.GitDirectory}",
            $"--work-tree={workTree}",
            $"--attr-source={command.AttributeSource ?? command.Repository.EmptyTree}",
            .. _isolation.CreateConfigurationArguments(command.Repository.Directory),
            .. command.Arguments
        ];

        Dictionary<string, string?> environment = _isolation.CreateEnvironment();
        if (command.IndexFile is not null)
        {
            environment["GIT_INDEX_FILE"] = command.IndexFile;
        }

        if (command.Remote is not null)
        {
            AddConfiguration(environment, command.Remote.Configuration);
        }

        return ExecuteAsync(
            command.Name,
            arguments,
            workTree,
            environment,
            command.StandardInput,
            command.ExpectedExitCodes,
            cancellationToken);
    }

    /// <summary>Creates an empty repository in an existing empty directory.</summary>
    public async Task InitializeAsync(SourceRepository repository, CancellationToken cancellationToken)
    {
        List<string> arguments =
        [
            "--no-pager",
            .. _isolation.CreateConfigurationArguments(repository.Directory),
            "init",
            "--quiet",
            $"--object-format={repository.ObjectFormat}",
            $"--template={_isolation.EmptyDirectory}",
            "--initial-branch=unused",
            repository.Directory
        ];
        await ExecuteAsync(
            "init",
            arguments,
            repository.Directory,
            _isolation.CreateEnvironment(),
            standardInput: null,
            expectedExitCodes: [0],
            cancellationToken);

        string configuration = Path.Combine(repository.GitDirectory, "config");
        await File.AppendAllTextAsync(configuration, RepositoryConfiguration, cancellationToken);
    }

    private async Task<ProcessResult> ExecuteAsync(
        string name,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        string? standardInput,
        IReadOnlyList<int> expectedExitCodes,
        CancellationToken cancellationToken)
    {
        _isolation.EnsureFiles();
        ResolvedTool git = tools.Locate("git");
        ProcessRequest request = new()
        {
            FileName = git.FileName,
            Arguments = [.. git.PrefixArguments, .. arguments],
            WorkingDirectory = workingDirectory,
            Environment = environment,
            StandardInput = standardInput,
            Timeout = TimeSpan.FromMinutes(settings.Limits.GitTimeoutMinutes),
            MaxOutputBytes = settings.Limits.MaxProcessOutputMegabytes * 1024L * 1024L
        };

        ProcessResult result = await processes.RunAsync(request, cancellationToken);
        ThrowOnFailure(name, result, expectedExitCodes);
        return result;
    }

    private void ThrowOnFailure(string name, ProcessResult result, IReadOnlyList<int> expectedExitCodes)
    {
        if (result.TimedOut)
        {
            string limit = settings.Limits.GitTimeoutMinutes.ToString(CultureInfo.InvariantCulture);
            throw new GitCommandException(name, $"no result within {limit} minutes", timedOut: true);
        }

        if (!expectedExitCodes.Contains(result.ExitCode))
        {
            string error = redactor.Summarize(result.StandardError, MaxErrorLength);
            throw new GitCommandException(name, $"exit code {result.ExitCode}. {error}");
        }

        if (result.OutputTruncated)
        {
            throw new GitCommandException(name, "the output is larger than the configured limit");
        }
    }

    private static void AddConfiguration(
        Dictionary<string, string?> environment,
        IReadOnlyList<KeyValuePair<string, string>> configuration)
    {
        environment["GIT_CONFIG_COUNT"] = configuration.Count.ToString(CultureInfo.InvariantCulture);
        for (int index = 0; index < configuration.Count; index++)
        {
            string suffix = index.ToString(CultureInfo.InvariantCulture);
            environment[$"GIT_CONFIG_KEY_{suffix}"] = configuration[index].Key;
            environment[$"GIT_CONFIG_VALUE_{suffix}"] = configuration[index].Value;
        }
    }
}

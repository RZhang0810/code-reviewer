using System.Diagnostics;
using CodeReviewer.Checkout;
using CodeReviewer.Secrets;

namespace CodeReviewer.Diagnostics;

/// <summary>
/// Builds the head commit offline in a container when the change can affect a .NET build, then builds the base commit
/// to find out which messages are new. Only one build runs at a time to protect the computer.
/// </summary>
internal sealed class DotNetBuildCheck(
    BuildContainer container,
    BuildBaselineCache baselines,
    DockerEngine docker,
    ReviewerSettings settings,
    ISecretRedactor redactor,
    ILogger<DotNetBuildCheck> logger)
{
    public const string Name = ".NET build";

    private const int MaxListedTargets = 3;
    private const int MaxTargetNameLength = 120;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _leftoversRemoved;

    public async Task<DiagnosticCheck> RunAsync(
        ChangeSet changes,
        string baseSha,
        bool required,
        DiagnosticsWorkspace workspace,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> files = await workspace.ListFilesAsync(workspace.HeadSha, cancellationToken);
        if (!BuildTargetSelector.HasBuildFiles(files))
        {
            return CreateCheck(DiagnosticState.NotApplicable, "The repository has no .NET solution or project.", required);
        }

        List<string> changedPaths = changes.Files
            .SelectMany(file => new[] { file.OldPath, file.NewPath })
            .Where(path => !string.IsNullOrEmpty(path))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (!BuildTargetSelector.AffectsBuild(files, changedPaths))
        {
            return CreateCheck(DiagnosticState.NotApplicable, "No changed file affects a .NET build.", required);
        }

        if (!settings.Build.Enabled)
        {
            return CreateCheck(DiagnosticState.Skipped, "Builds are turned off in the reviewer's settings.", required);
        }

        BuildTargets targets = BuildTargetSelector.Select(files, changedPaths);
        if (targets.Paths.Count == 0)
        {
            return CreateCheck(
                DiagnosticState.Skipped,
                "There is no single root solution or project, and the changed files belong to no project.",
                required);
        }

        Stopwatch timer = Stopwatch.StartNew();
        await _gate.WaitAsync(cancellationToken);
        long queueMs = timer.ElapsedMilliseconds;
        try
        {
            return await BuildAsync(changes, changedPaths, baseSha, targets, required, workspace, cancellationToken);
        }
        finally
        {
            _gate.Release();
            logger.LogInformation(
                "Build checks for {MergeRequest} took {TotalMs} ms including {QueueMs} ms in the queue.",
                workspace.MergeRequest, timer.ElapsedMilliseconds, queueMs);
        }
    }

    private async Task<DiagnosticCheck> BuildAsync(
        ChangeSet changes,
        List<string> changedPaths,
        string baseSha,
        BuildTargets targets,
        bool required,
        DiagnosticsWorkspace workspace,
        CancellationToken cancellationToken)
    {
        Stopwatch timer = Stopwatch.StartNew();
        DockerStatus host = await docker.InspectAsync(cancellationToken);
        logger.LogInformation(
            "Docker availability check for {MergeRequest} took {ElapsedMs} ms.",
            workspace.MergeRequest, timer.ElapsedMilliseconds);
        if (host.Problem is not null)
        {
            return CreateCheck(DiagnosticState.Skipped, host.Problem, required);
        }

        if (!Directory.Exists(BuildContainer.ResolvePackageCache(settings.Build)))
        {
            return CreateCheck(DiagnosticState.Skipped, "The configured NuGet package cache does not exist.", required);
        }

        await RemoveLeftoversOnceAsync(cancellationToken);
        BuildResult head = await container.BuildAsync(
            workspace,
            workspace.HeadSha,
            targets.Paths,
            host,
            cancellationToken);
        if (head.Outcome == BuildOutcome.Unavailable)
        {
            string skipped = $"{DescribeTargets(targets)} could not be built. {head.Reason}";
            return CreateCheck(DiagnosticState.Skipped, skipped, required);
        }

        BuildBaseline? baseline = head.Diagnostics.Count > 0 && settings.Build.CompareBaseline
            ? await TryBuildBaselineAsync(baseSha, changedPaths, targets, host, workspace, cancellationToken)
            : null;
        RepositoryFiles headFiles = new(await workspace.ListFilesAsync(workspace.HeadSha, cancellationToken));
        List<DiagnosticMessage> messages = Classify(head, changes, headFiles, baseline);
        string summary = Summarize(head, targets, messages, baseline);
        return CreateCheck(
            head.Outcome == BuildOutcome.Succeeded ? DiagnosticState.Passed : DiagnosticState.Failed,
            summary,
            required,
            DiagnosticMessageList.Create(messages, redactor));
    }

    /// <summary>Leftovers come only from an earlier process, so one confirmed cleanup is enough.</summary>
    private async Task RemoveLeftoversOnceAsync(CancellationToken cancellationToken)
    {
        if (!_leftoversRemoved)
        {
            _leftoversRemoved = await docker.RemoveLeftoverContainersAsync(cancellationToken);
        }
    }

    /// <summary>Returns null when the base commit cannot be read. That leaves the provenance unknown.</summary>
    private async Task<BuildBaseline?> TryBuildBaselineAsync(
        string baseSha,
        List<string> changedPaths,
        BuildTargets headTargets,
        DockerStatus host,
        DiagnosticsWorkspace workspace,
        CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<string> files = await workspace.ListFilesAsync(baseSha, cancellationToken);
            BuildTargets targets = BuildTargetSelector.Select(files, changedPaths);
            RepositoryFiles baseFiles = new(files);
            if (targets.Paths.Count == 0)
            {
                bool noProjects = !BuildTargetSelector.HasBuildFiles(files);
                return new BuildBaseline(baseFiles, new Dictionary<string, int>(), BuildOutcome.Succeeded, noProjects);
            }

            BuildBaseline baseline = await baselines.GetOrBuildAsync(
                workspace, baseSha, targets, baseFiles, host, cancellationToken);

            // With other targets, a message can be missing only because its project was not built.
            bool sameTargets = targets.Paths.SequenceEqual(headTargets.Paths, StringComparer.Ordinal);
            return baseline with { Complete = baseline.Complete && sameTargets && headTargets.OmittedCount == 0 };
        }
        catch (Exception exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            logger.LogWarning(
                "The base commit of {MergeRequest} could not be built: {ErrorType}: {Error}",
                workspace.MergeRequest,
                exception.GetType().Name,
                redactor.Summarize(exception.Message));
            return null;
        }
    }

    private static List<DiagnosticMessage> Classify(
        BuildResult head,
        ChangeSet changes,
        RepositoryFiles headFiles,
        BuildBaseline? baseline)
    {
        IEnumerable<(BuildDiagnostic Diagnostic, DiagnosticProvenance Provenance)> classified = baseline is null
            ? head.Diagnostics.Select(diagnostic => (diagnostic, DiagnosticProvenance.Unknown))
            : new BuildProvenance(changes, headFiles, baseline).Classify(head.Diagnostics);
        return classified
            .Select(item => new DiagnosticMessage(
                item.Diagnostic.Path,
                item.Diagnostic.Line,
                item.Diagnostic.IsError ? DiagnosticMessageList.Error : DiagnosticMessageList.Warning,
                item.Diagnostic.Code,
                item.Diagnostic.Message,
                item.Provenance))
            .ToList();
    }

    private string Summarize(
        BuildResult head,
        BuildTargets targets,
        List<DiagnosticMessage> messages,
        BuildBaseline? baseline)
    {
        int errors = messages.Count(message => message.Severity == DiagnosticMessageList.Error);
        string errorCount = DiagnosticMessageList.Count(errors, DiagnosticMessageList.Error);
        string warningCount = DiagnosticMessageList.Count(messages.Count - errors, DiagnosticMessageList.Warning);
        List<string> parts = [$"Built {DescribeTargets(targets)} in an offline container: {errorCount}, {warningCount}."];
        if (targets.OmittedCount > 0)
        {
            parts.Add($"Not built because of the limit: {DiagnosticMessageList.Count(targets.OmittedCount, "affected project")}.");
        }

        if (head.Reason is not null)
        {
            parts.Add($"Part of the source could not be checked. {head.Reason}");
        }

        if (messages.Count > 0)
        {
            parts.Add(DescribeProvenance(messages, baseline));
        }

        if (messages.Count > DiagnosticMessageList.Maximum)
        {
            parts.Add($"Only {DiagnosticMessageList.Maximum} messages are kept, errors first.");
        }

        return string.Join(' ', parts);
    }

    private string DescribeProvenance(List<DiagnosticMessage> messages, BuildBaseline? baseline)
    {
        if (!settings.Build.CompareBaseline)
        {
            return "The base commit was not built, so it is unknown which messages are new.";
        }

        if (baseline is null)
        {
            return "The base commit could not be built, so it is unknown which messages are new.";
        }

        int introduced = messages.Count(message => message.Provenance == DiagnosticProvenance.Introduced);
        int preExisting = messages.Count(message => message.Provenance == DiagnosticProvenance.PreExisting);
        int unknown = messages.Count - introduced - preExisting;
        string counts = $"{introduced} introduced, {preExisting} pre-existing, {unknown} unknown.";
        return baseline.Outcome switch
        {
            BuildOutcome.Unavailable =>
                $"The base commit could not be built, so only messages in new files are known to be new: {counts} {baseline.Reason}",
            BuildOutcome.Failed =>
                $"Compared with the base commit, whose build also failed and may hide earlier messages: {counts}",
            _ => $"Compared with a build of the base commit: {counts}"
        };
    }

    private string DescribeTargets(BuildTargets targets)
    {
        IEnumerable<string> names = targets.Paths
            .Take(MaxListedTargets)
            .Select(target => redactor.Summarize(target, MaxTargetNameLength));
        int more = targets.Paths.Count - MaxListedTargets;
        return string.Join(", ", names) + (more > 0 ? $" and {more} more" : string.Empty);
    }

    private DiagnosticCheck CreateCheck(
        DiagnosticState state,
        string summary,
        bool required,
        IReadOnlyList<DiagnosticMessage>? messages = null) =>
        new(Name, state, redactor.Redact(summary), required, messages ?? []);
}

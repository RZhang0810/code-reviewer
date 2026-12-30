using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using CodeReviewer.Checkout;
using CodeReviewer.Persistence;

namespace CodeReviewer.Diagnostics;

/// <summary>Reuses only complete, successful base builds. A cache failure must never suppress a real build.</summary>
internal sealed class BuildBaselineCache(
    BuildBaselineStore store,
    BuildContainer container,
    ReviewerSettings settings,
    ILogger<BuildBaselineCache> logger)
{
    public async Task<BuildBaseline> GetOrBuildAsync(
        DiagnosticsWorkspace workspace,
        string sha,
        BuildTargets targets,
        RepositoryFiles files,
        DockerStatus host,
        CancellationToken cancellationToken)
    {
        Stopwatch timer = Stopwatch.StartNew();
        ProjectKey project = workspace.MergeRequest.Project;
        string? key = null;
        try
        {
            if (targets.OmittedCount == 0)
            {
                key = CreateKey(project, sha, targets.Paths, host, cancellationToken);
                Dictionary<string, int>? cached = await store.FindAsync(key, cancellationToken);
                if (cached is not null)
                {
                    logger.LogInformation(
                        "Reused the base build for {MergeRequest} at {Commit} in {ElapsedMs} ms.",
                        workspace.MergeRequest, sha, timer.ElapsedMilliseconds);
                    return new BuildBaseline(files, cached, BuildOutcome.Succeeded, Complete: true);
                }
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Could not read the build cache ({ErrorType}). Building the base.", exception.GetType().Name);
            key = null;
        }

        logger.LogInformation(
            "Building the base for {MergeRequest} at {Commit} after a {LookupMs} ms cache check.",
            workspace.MergeRequest, sha, timer.ElapsedMilliseconds);
        BuildResult result = await container.BuildAsync(workspace, sha, targets.Paths, host, cancellationToken);
        Dictionary<string, int> counts = result.Diagnostics.CountBy(item => item.Fingerprint(item.Path)).ToDictionary();
        bool complete = result.Complete && targets.OmittedCount == 0;
        if (key is not null && complete && result.Outcome == BuildOutcome.Succeeded && !result.Diagnostics.Any(d => d.IsError))
        {
            try
            {
                // A concurrent NuGet restore can change the set of packages visible to the container.
                if (key == CreateKey(project, sha, targets.Paths, host, cancellationToken))
                {
                    await store.SaveAsync(key, counts, cancellationToken);
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("Could not save the base build ({ErrorType}).", exception.GetType().Name);
            }
        }

        return new BuildBaseline(files, counts, result.Outcome, complete, result.Reason);
    }

    private string CreateKey(
        ProjectKey project,
        string sha,
        IReadOnlyList<string> targets,
        DockerStatus host,
        CancellationToken cancellationToken)
    {
        // NuGet installs immutable versions. The directory listing includes their timestamps, so installs,
        // removals and reinstalls invalidate the entry without opening every package file on Windows.
        DirectoryInfo root = new(BuildContainer.ResolvePackageCache(settings.Build));
        SortedDictionary<string, long> versions = new(StringComparer.Ordinal);
        foreach (DirectoryInfo package in root.EnumerateDirectories())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (SafeDirectory.IsLink(package.Attributes))
            {
                throw new IOException("Cannot track linked packages.");
            }

            foreach (DirectoryInfo version in package.EnumerateDirectories())
            {
                if (SafeDirectory.IsLink(version.Attributes))
                {
                    throw new IOException("Cannot track linked package versions.");
                }

                versions.Add($"{package.Name}/{version.Name}", version.LastWriteTimeUtc.Ticks);
            }
        }

        byte[] data = JsonSerializer.SerializeToUtf8Bytes(new
        {
            project,
            sha,
            targets,
            host.ImageId,
            host.Cpus,
            host.MemoryMegabytes,
            settings.Build,
            settings.Limits.MaxProcessOutputMegabytes,
            // A deterministic build changes this ID with the code or any embedded build script or config.
            typeof(BuildContainer).Module.ModuleVersionId,
            root.FullName,
            versions
        });
        return Convert.ToHexStringLower(SHA256.HashData(data));
    }
}

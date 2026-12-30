using System.Text.RegularExpressions;
using CodeReviewer.Processes;

namespace CodeReviewer.Configuration;

/// <summary>Checks a settings object without file, secret or network access.</summary>
internal sealed partial class SettingsValidator(ReviewerSettings settings)
{
    private const int MinutesPerDay = 24 * 60;

    private readonly List<SettingsProblem> _problems = [];

    public IReadOnlyList<SettingsProblem> Validate()
    {
        HashSet<string> invalidInstances = ValidateInstances();
        ValidateWebhook(settings.Webhook);
        ValidateTunnel(settings.Tunnel);
        ValidateExecutables();
        _problems.AddRange(new ModelSettingsValidator(settings.Models).Validate());
        ValidateLimits(settings.Limits);
        ValidateRetention(settings.Retention);
        ValidateBuild(settings.Build);
        ValidateWorkspaceRoot();
        _problems.AddRange(new ProjectSettingsValidator(settings, invalidInstances).Validate());
        return _problems;
    }

    private HashSet<string> ValidateInstances()
    {
        HashSet<string> invalid = new(StringComparer.Ordinal);
        Dictionary<string, Uri> addresses = new(StringComparer.Ordinal);
        foreach ((string key, GitLabInstanceSettings instance) in settings.Instances)
        {
            if (!SafeName.IsValid(key))
            {
                AddInstanceProblem(invalid, key, $"The instance key is not valid. {SafeName.Rule}");
            }

            if (GitLabBaseUrl.TryParse(instance.BaseUrl, out Uri? address, out string? problem))
            {
                addresses[key] = address;
            }
            else
            {
                invalid.Add(key);
                Add($"instances.{key}.baseUrl", problem);
            }
        }

        // Instance keys become directory names, so keys that differ only in case would share a directory.
        ReportRepeatedInstances(invalid, settings.Instances.Keys, key => key, "Another instance key differs only in case.");
        ReportRepeatedInstances(
            invalid,
            addresses.Keys,
            key => addresses[key].AbsoluteUri,
            "Another instance has the same address. Use one instance key for each GitLab installation.");
        return invalid;
    }

    private void ReportRepeatedInstances(
        HashSet<string> invalid,
        IEnumerable<string> keys,
        Func<string, string> selector,
        string message)
    {
        foreach (string key in keys
            .GroupBy(selector, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group))
        {
            AddInstanceProblem(invalid, key, message);
        }
    }

    private void AddInstanceProblem(HashSet<string> invalid, string key, string message)
    {
        invalid.Add(key);
        Add($"instances.{key}", message);
    }

    private void ValidateWebhook(WebhookSettings webhook)
    {
        CheckRange("webhook.port", webhook.Port, 1, 65535);
        CheckRange("webhook.maxBodyBytes", webhook.MaxBodyBytes, 1024, 100 * 1024 * 1024);
        CheckRange("webhook.timestampToleranceSeconds", webhook.TimestampToleranceSeconds, 1, 3600);
        if (!WebhookPathPattern().IsMatch(webhook.Path))
        {
            Add(
                "webhook.path",
                "Use a fixed path such as /webhooks/gitlab. It must start with a slash, must not end with one and must "
                + "not contain route parameters.");
        }
    }

    private void ValidateTunnel(TunnelSettings tunnel)
    {
        if (!tunnel.Enabled)
        {
            return;
        }

        if (!HostNamePattern().IsMatch(tunnel.Domain))
        {
            Add(
                "tunnel.domain",
                "Set the reserved ngrok host name only, such as reviewer.example.com, without a scheme, port or path.");
        }

        if (!SafeName.IsValid(tunnel.AuthtokenRef))
        {
            Add("tunnel.authtokenRef", $"The secret reference is not valid. {SafeName.Rule}");
        }
    }

    private void ValidateExecutables()
    {
        foreach ((string tool, string path) in settings.Executables)
        {
            if (!KnownTools.Names.Contains(tool))
            {
                Add($"executables.{tool}", $"Unknown tool. Use one of: {string.Join(", ", KnownTools.Names)}.");
            }
            else if (!IsAbsolutePath(path))
            {
                Add($"executables.{tool}", "Use an absolute path. Environment variables such as %LOCALAPPDATA% are allowed.");
            }
        }
    }

    private void ValidateLimits(LimitSettings limits)
    {
        CheckRange("limits.concurrentReviews", limits.ConcurrentReviews, 1, 32);
        CheckRange("limits.concurrentModelProcesses", limits.ConcurrentModelProcesses, 1, 64);
        CheckRange("limits.reconcileIntervalSeconds", limits.ReconcileIntervalSeconds, 10, 24 * 3600);
        CheckRange("limits.generalTurnMinutes", limits.GeneralTurnMinutes, 1, MinutesPerDay);
        CheckRange("limits.inDepthTurnMinutes", limits.InDepthTurnMinutes, 1, MinutesPerDay);
        CheckRange("limits.dispatchTurnMinutes", limits.DispatchTurnMinutes, 1, MinutesPerDay);
        CheckRange("limits.generalJobMinutes", limits.GeneralJobMinutes, 1, 7 * MinutesPerDay);
        CheckRange("limits.inDepthJobMinutes", limits.InDepthJobMinutes, 1, 7 * MinutesPerDay);
        CheckRange("limits.jobLeaseSeconds", limits.JobLeaseSeconds, 30, 3600);
        CheckRange("limits.maxJobAttempts", limits.MaxJobAttempts, 1, 20);
        CheckRange("limits.maxReplacements", limits.MaxReplacements, 0, 20);
        CheckRange("limits.maxContinuationBatches", limits.MaxContinuationBatches, 0, 50);
        CheckRange("limits.gitTimeoutMinutes", limits.GitTimeoutMinutes, 1, MinutesPerDay);
        CheckRange("limits.buildTimeoutMinutes", limits.BuildTimeoutMinutes, 1, MinutesPerDay);
        CheckRange("limits.maxProcessOutputMegabytes", limits.MaxProcessOutputMegabytes, 1, 512);
        CheckRange("limits.gitLabRequestTimeoutSeconds", limits.GitLabRequestTimeoutSeconds, 1, 600);
        CheckRange("limits.maxGitLabReadAttempts", limits.MaxGitLabReadAttempts, 1, 20);

        if (limits.GeneralJobMinutes < limits.GeneralTurnMinutes)
        {
            Add("limits.generalJobMinutes", "A job must last at least as long as one model turn (limits.generalTurnMinutes).");
        }

        if (limits.InDepthJobMinutes < limits.InDepthTurnMinutes)
        {
            Add("limits.inDepthJobMinutes", "A job must last at least as long as one model turn (limits.inDepthTurnMinutes).");
        }
    }

    private void ValidateRetention(RetentionSettings retention)
    {
        CheckRange("retention.inboxDays", retention.InboxDays, 1, 3650);
        CheckRange("retention.jobDays", retention.JobDays, 1, 3650);
        CheckRange("retention.evidenceDays", retention.EvidenceDays, 1, 3650);
    }

    private void ValidateBuild(BuildSettings build)
    {
        if (!build.Enabled)
        {
            return;
        }

        if (!ImagePattern().IsMatch(build.DotNetImage))
        {
            Add("build.dotNetImage", "Use a Docker image name such as mcr.microsoft.com/dotnet/sdk:10.0.");
        }

        if (!IsAbsolutePath(build.NuGetPackagesDirectory))
        {
            Add("build.nuGetPackagesDirectory", @"Use an absolute path such as %USERPROFILE%\.nuget\packages.");
        }

        if (!(build.Cpus is >= 0.1 and <= 256))
        {
            Add("build.cpus", "Use a value from 0.1 to 256.");
        }

        CheckRange("build.memoryMegabytes", build.MemoryMegabytes, 256, 1024 * 1024);
    }

    private void ValidateWorkspaceRoot()
    {
        if (settings.WorkspaceRoot is string root && !IsAbsolutePath(root))
        {
            Add("workspaceRoot", "Use an absolute path, or remove the setting to use the data directory.");
        }
    }

    private void CheckRange(string setting, long value, long minimum, long maximum)
    {
        if (value < minimum || value > maximum)
        {
            Add(setting, $"Use a value from {minimum} to {maximum}.");
        }
    }

    private void Add(string setting, string message) => _problems.Add(new SettingsProblem(setting, message));

    /// <summary>An unknown variable stays in the text, so a path that starts with one is not absolute.</summary>
    internal static bool IsAbsolutePath(string path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(Environment.ExpandEnvironmentVariables(path));

    [GeneratedRegex(@"\A(?:/(?!\.{1,2}(?:/|\z))[A-Za-z0-9._~-]{1,100}){1,10}\z", RegexOptions.CultureInvariant)]
    private static partial Regex WebhookPathPattern();

    [GeneratedRegex(
        @"\A(?=.{1,253}\z)[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)+\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HostNamePattern();

    [GeneratedRegex(@"\A[a-z0-9][A-Za-z0-9._:/@-]{0,254}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ImagePattern();
}

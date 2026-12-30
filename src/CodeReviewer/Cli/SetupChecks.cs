using System.Diagnostics;
using CodeReviewer.Hosting;
using CodeReviewer.Persistence;
using CodeReviewer.Secrets;

namespace CodeReviewer.Cli;

/// <summary>Doctor checks of the files, secrets and ports of this application.</summary>
internal sealed class SetupChecks(
    AppPaths paths,
    ReviewerSettings settings,
    IProjectRegistry registry,
    ISecretStore secrets,
    IDatabase database,
    ITrackingStore tracking)
{
    private const string NgrokProcessName = "ngrok";

    public void CheckSettings(DoctorReport report)
    {
        foreach (string warning in PrivateStorage.GetAccessWarnings(paths))
        {
            report.Warn("directory permissions", warning);
        }

        if (File.Exists(paths.SettingsFile))
        {
            report.Ok("settings file", paths.SettingsFile);
        }
        else
        {
            report.Fail(
                "settings file",
                $"{paths.SettingsFile} does not exist. 'tunnel configure' and 'projects add <alias>' create it.");
        }

        // Problems of stored secrets are reported once, by the check of that secret.
        HashSet<string> references = GetSecrets().Select(secret => secret.Reference).ToHashSet(StringComparer.Ordinal);
        foreach (SettingsProblem problem in registry.Problems.Where(problem => !references.Contains(problem.Setting)))
        {
            report.Fail(problem.Setting, problem.Message);
        }
    }

    public void CheckSecrets(DoctorReport report)
    {
        foreach ((string reference, string setup) in GetSecrets())
        {
            string subject = $"secret {reference}";
            SettingsProblem? known = registry.Problems.FirstOrDefault(problem => problem.Setting == reference);
            if (known is not null)
            {
                report.Fail(subject, known.Message);
            }
            else if (!secrets.Exists(reference))
            {
                report.Fail(subject, $"Not stored. Run '{setup}'.");
            }
            else if (secrets.TryRead(reference) is null)
            {
                report.Fail(subject, $"This Windows account cannot decrypt it. Run '{setup}' to store it again.");
            }
            else
            {
                report.Ok(subject, "Stored.");
            }
        }
    }

    public async Task CheckDatabaseAsync(DoctorReport report, CancellationToken cancellationToken)
    {
        if (!File.Exists(paths.DatabaseFile))
        {
            report.Info("database", "Not created yet. 'run' creates it.");
            return;
        }

        await database.InitializeAsync(cancellationToken);
        report.Ok("database", $"{paths.DatabaseFile} opens and has the current schema.");
        foreach (ProjectSettings project in settings.Projects)
        {
            ProjectKey key = new(project.Instance, project.ProjectId);
            foreach (TrackedMergeRequest tracked in await tracking.ListAsync(key, cancellationToken))
            {
                if (tracked.CheckoutProblem is { } problem)
                {
                    report.Warn($"checkout {project.Alias} !{tracked.Key.Iid}", problem);
                }
            }
        }
    }

    public void CheckPortAndTunnel(DoctorReport report)
    {
        bool isRunning = HostLock.IsHeld(paths);
        CheckPort(report, isRunning);
        CheckTunnel(report, isRunning);
    }

    private void CheckPort(DoctorReport report, bool isRunning)
    {
        int port = settings.Webhook.Port;
        string subject = $"port {port} (webhook.port)";
        IReadOnlyList<PortListener> listeners = PortInspector.FindListeners(port);
        string names = string.Join(", ", listeners);
        if (isRunning)
        {
            report.Ok(
                subject,
                listeners.Count == 0
                    ? "The reviewer is starting or stopping."
                    : $"The reviewer is running. Listener: {names}.");
        }
        else if (listeners.Count == 0)
        {
            report.Ok(subject, "Free.");
        }
        else
        {
            report.Fail(subject, $"Used by {names}. Stop that program, for example the old reviewer, before 'run'.");
        }
    }

    private void CheckTunnel(DoctorReport report, bool isRunning)
    {
        const string Subject = "tunnel";
        if (!settings.Tunnel.Enabled)
        {
            report.Info(Subject, "Turned off by tunnel.enabled. Without another tunnel, mentions are found only by polling.");
            return;
        }

        int[] processes = FindNgrokProcesses();
        if (processes.Length > 0 && !isRunning)
        {
            report.Warn(
                Subject,
                $"ngrok already runs (process {string.Join(", ", processes)}). The reviewer does not start a second tunnel.");
        }
        else if (!string.IsNullOrWhiteSpace(settings.Tunnel.Domain))
        {
            report.Ok(
                Subject,
                $"https://{settings.Tunnel.Domain} forwards to 127.0.0.1:{settings.Webhook.Port} while 'run' is active.");
        }
    }

    /// <summary>Secrets of enabled projects and of the tunnel, each with the command that stores it.</summary>
    private IEnumerable<(string Reference, string Setup)> GetSecrets()
    {
        List<(string Reference, string Setup)> found = settings.Projects
            .Where(project => project.Enabled)
            .SelectMany(project => new[] { project.AccessTokenRef, project.SigningTokenRef }
                .Select(reference => (reference, $"projects configure {project.Alias}")))
            .ToList();
        if (settings.Tunnel.Enabled)
        {
            found.Add((settings.Tunnel.AuthtokenRef, "tunnel configure"));
        }

        return found
            .Where(secret => !string.IsNullOrWhiteSpace(secret.Reference))
            .DistinctBy(secret => secret.Reference, StringComparer.Ordinal);
    }

    private static int[] FindNgrokProcesses()
    {
        Process[] processes = Process.GetProcessesByName(NgrokProcessName);
        int[] ids = processes.Select(process => process.Id).ToArray();
        foreach (Process process in processes)
        {
            process.Dispose();
        }

        return ids;
    }
}

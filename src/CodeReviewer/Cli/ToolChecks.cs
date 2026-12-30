using CodeReviewer.Diagnostics;
using CodeReviewer.Models;
using CodeReviewer.Processes;

namespace CodeReviewer.Cli;

/// <summary>Doctor checks of the programs that the reviewer starts. No model is called and Docker is not started.</summary>
internal sealed class ToolChecks(
    ReviewerSettings settings,
    IToolLocator locator,
    IAgentInspector agents,
    IDiagnosticsRunner diagnostics)
{
    public void CheckTools(DoctorReport report)
    {
        foreach ((string tool, string? effectWhenMissing) in GetTools())
        {
            string subject = $"tool {tool}";
            try
            {
                ResolvedTool found = locator.Locate(tool);
                report.Ok(subject, string.Join(" ", found.PrefixArguments.Prepend(found.FileName)));
            }
            catch (ToolUnavailableException exception) when (effectWhenMissing is null)
            {
                report.Fail(subject, exception.Message);
            }
            catch (ToolUnavailableException exception)
            {
                report.Warn(subject, $"{exception.Message} {effectWhenMissing}");
            }
        }
    }

    public async Task CheckAgentsAsync(DoctorReport report, CancellationToken cancellationToken)
    {
        foreach (AgentCheck check in await agents.InspectAsync(cancellationToken))
        {
            string subject = $"agent {check.AgentKey}";
            if (check.Ready)
            {
                report.Ok(subject, check.Detail);
            }
            else
            {
                report.Fail(subject, check.Detail);
            }
        }
    }

    public async Task CheckBuildsAsync(DoctorReport report, CancellationToken cancellationToken) =>
        report.Info("builds (build.dotNetImage)", await diagnostics.DescribeAvailabilityAsync(cancellationToken));

    /// <summary>Tools in use, with the effect of a missing optional one. Null means that the reviewer needs the tool.</summary>
    private IEnumerable<(string Tool, string? EffectWhenMissing)> GetTools()
    {
        yield return ("git", null);
        foreach (AgentCli cli in settings.Models.Agents.Values.Select(agent => agent.Cli).Distinct().Order())
        {
            yield return (cli.ToString().ToLowerInvariant(), null);
        }

        if (settings.Tunnel.Enabled)
        {
            yield return ("ngrok", null);
        }

        yield return ("docker", "Reviews skip the .NET build.");
        yield return ("pwsh", "Reviews skip the PowerShell syntax check.");
    }
}

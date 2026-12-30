namespace CodeReviewer.Configuration;

/// <summary>An agent and the effort it uses for each review depth.</summary>
public sealed class AgentAssignment
{
    public string Agent { get; set; } = string.Empty;
    public string GeneralEffort { get; set; } = "high";
    public string InDepthEffort { get; set; } = "xhigh";
}

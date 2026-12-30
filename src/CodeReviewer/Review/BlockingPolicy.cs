namespace CodeReviewer.Review;

/// <summary>Decides which confirmed issues block. Models propose priorities, but they never decide this.</summary>
internal static class BlockingPolicy
{
    /// <summary>P0 and P1 block, P3 never does, and P2 blocks only with a documented project reason for its category.</summary>
    public static bool Blocks(ProjectSettings project, FindingPriority priority, string category) => priority switch
    {
        FindingPriority.P0 or FindingPriority.P1 => true,
        FindingPriority.P2 => FindP2Reason(project, category) is not null,
        _ => false
    };

    /// <summary>The project's documented reason, or null when the priority does not depend on project policy.</summary>
    public static string? GetPolicyReason(ProjectSettings project, FindingPriority priority, string category) =>
        priority == FindingPriority.P2 ? FindP2Reason(project, category) : null;

    private static string? FindP2Reason(ProjectSettings project, string category)
    {
        foreach ((string name, string reason) in project.BlockingP2Categories)
        {
            if (string.Equals(name.Trim(), category, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(reason))
            {
                return reason.Trim();
            }
        }

        return null;
    }
}

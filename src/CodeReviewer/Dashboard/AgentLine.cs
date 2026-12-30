using CodeReviewer.Models;

namespace CodeReviewer.Dashboard;

/// <summary>One agent of a review, ready to show.</summary>
internal sealed record AgentLine(string Name, string Effort, AgentActivityState State, string Status, TimeSpan? Elapsed);

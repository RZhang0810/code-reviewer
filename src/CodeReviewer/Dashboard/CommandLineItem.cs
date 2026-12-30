namespace CodeReviewer.Dashboard;

/// <summary>A model turn outside a review, such as reading a request or answering a question.</summary>
internal sealed record CommandLineItem(string Project, long Iid, AgentLine Agent);

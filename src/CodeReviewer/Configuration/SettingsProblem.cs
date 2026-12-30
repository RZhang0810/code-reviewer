namespace CodeReviewer.Configuration;

/// <summary>A configuration problem that names the setting and never includes a secret value.</summary>
/// <param name="Setting">Setting or secret reference name.</param>
/// <param name="Message">What is wrong and how to fix it.</param>
/// <param name="Project">The only project affected, or null when it affects the whole application.</param>
public sealed record SettingsProblem(string Setting, string Message, ProjectKey? Project = null);

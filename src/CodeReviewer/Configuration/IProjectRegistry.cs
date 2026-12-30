using System.Diagnostics.CodeAnalysis;

namespace CodeReviewer.Configuration;

/// <summary>Configured projects whose settings are valid. A project with a settings problem is left out and reported.</summary>
public interface IProjectRegistry
{
    IReadOnlyList<ProjectContext> Projects { get; }

    /// <summary>Problems found at startup, including those that disabled a project.</summary>
    IReadOnlyList<SettingsProblem> Problems { get; }

    bool TryGet(ProjectKey key, [NotNullWhen(true)] out ProjectContext? project);

    /// <summary>Finds a project by its route key. The match is exact and case-sensitive.</summary>
    bool TryGetByRoute(string routeKey, [NotNullWhen(true)] out ProjectContext? project);

    /// <summary>
    /// Finds the only project with this numeric ID among projects without a route key. Returns false when none or
    /// more than one instance has it, because an ambiguous mapping must be rejected.
    /// </summary>
    bool TryGetByUnroutedId(long projectId, [NotNullWhen(true)] out ProjectContext? project);
}

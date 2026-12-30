namespace CodeReviewer.Diagnostics;

/// <summary>Decides from file names whether a change needs a .NET build and what to build.</summary>
internal static class BuildTargetSelector
{
    private const int MaxTargets = 8;

    private static readonly HashSet<string> ProjectExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".csproj", ".vbproj", ".fsproj"
    };

    private static readonly HashSet<string> BuildExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".vb", ".fs", ".fsi", ".razor", ".cshtml", ".xaml", ".axaml", ".resx", ".proto", ".snk",
        ".csproj", ".vbproj", ".fsproj", ".shproj", ".projitems", ".props", ".targets", ".sln", ".slnx",
        ".ruleset", ".editorconfig", ".globalconfig"
    };

    private static readonly HashSet<string> BuildFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "global.json", "nuget.config", "packages.config", "packages.lock.json"
    };

    /// <summary>These matter only next to a project, for example settings files copied to the output.</summary>
    private static readonly HashSet<string> ProjectContentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".config", ".xml", ".settings", ".manifest"
    };

    public static bool HasBuildFiles(IReadOnlyList<string> files) =>
        files.Any(file => IsProject(file) || IsSolution(file));

    public static bool AffectsBuild(IReadOnlyList<string> files, IReadOnlyCollection<string> changedPaths)
    {
        HashSet<string> projectDirectories = files
            .Where(IsProject)
            .Select(RepositoryPath.DirectoryOf)
            .ToHashSet(StringComparer.Ordinal);
        return changedPaths.Any(path =>
            BuildExtensions.Contains(Path.GetExtension(path))
            || BuildFileNames.Contains(Path.GetFileName(path))
            || (ProjectContentExtensions.Contains(Path.GetExtension(path))
                && projectDirectories.Contains(RepositoryPath.DirectoryOf(path))));
    }

    /// <summary>
    /// Prefers the only root solution, then the only root project. When neither is clear, it takes the projects that
    /// contain the changed files.
    /// </summary>
    public static BuildTargets Select(IReadOnlyList<string> files, IReadOnlyCollection<string> changedPaths)
    {
        // Targets are passed to the container one per line.
        List<string> usable = files.Where(file => !file.Any(char.IsControl)).ToList();
        string? rootTarget = FindRootTarget(usable.Where(file => !file.Contains('/')).ToList());
        if (rootTarget is not null)
        {
            return new BuildTargets([rootTarget], 0);
        }

        List<string> affected = FindAffectedProjects(usable, changedPaths);
        return new BuildTargets(affected.Take(MaxTargets).ToList(), Math.Max(0, affected.Count - MaxTargets));
    }

    private static string? FindRootTarget(List<string> rootFiles)
    {
        List<string> solutions = rootFiles.Where(file => HasExtension(file, ".slnx")).ToList();
        if (solutions.Count == 0)
        {
            solutions = rootFiles.Where(file => HasExtension(file, ".sln")).ToList();
        }

        List<string> candidates = solutions.Count > 0 ? solutions : rootFiles.Where(IsProject).ToList();
        return candidates.Count == 1 ? candidates[0] : null;
    }

    private static List<string> FindAffectedProjects(List<string> files, IReadOnlyCollection<string> changedPaths)
    {
        ILookup<string, string> projectsByDirectory = files
            .Where(IsProject)
            .ToLookup(RepositoryPath.DirectoryOf, StringComparer.Ordinal);
        SortedSet<string> affected = new(StringComparer.Ordinal);
        foreach (string path in changedPaths)
        {
            string directory = RepositoryPath.DirectoryOf(path);
            affected.UnionWith(FindNearestProjects(projectsByDirectory, directory)
                ?? FindProjectsBelow(projectsByDirectory, directory));
        }

        return [.. affected];
    }

    private static IEnumerable<string>? FindNearestProjects(ILookup<string, string> projectsByDirectory, string directory)
    {
        while (true)
        {
            if (projectsByDirectory.Contains(directory))
            {
                return projectsByDirectory[directory];
            }

            if (directory.Length == 0)
            {
                return null;
            }

            directory = RepositoryPath.DirectoryOf(directory);
        }
    }

    /// <summary>A shared file above the projects, such as Directory.Build.props, affects every project below it.</summary>
    private static IEnumerable<string> FindProjectsBelow(ILookup<string, string> projectsByDirectory, string directory)
    {
        string prefix = directory.Length == 0 ? string.Empty : directory + "/";
        return projectsByDirectory
            .Where(group => group.Key.StartsWith(prefix, StringComparison.Ordinal))
            .SelectMany(group => group);
    }

    private static bool IsProject(string path) => ProjectExtensions.Contains(Path.GetExtension(path));

    private static bool IsSolution(string path) => HasExtension(path, ".sln") || HasExtension(path, ".slnx");

    private static bool HasExtension(string path, string extension) =>
        path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
}

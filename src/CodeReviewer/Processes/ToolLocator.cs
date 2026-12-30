using System.Collections.Concurrent;

namespace CodeReviewer.Processes;

/// <summary>Resolves tool names to executables that can start without a shell.</summary>
internal sealed class ToolLocator(ReviewerSettings settings, AppPaths paths) : IToolLocator
{
    private const string NodeExecutable = "node.exe";
    private const string CodexShim = "codex.cmd";
    private const string CodexScript = @"node_modules\@openai\codex\bin\codex.js";

    private readonly ConcurrentDictionary<string, ResolvedTool> _found = new(StringComparer.Ordinal);

    public ResolvedTool Locate(string tool)
    {
        if (!KnownTools.Names.Contains(tool))
        {
            throw new ArgumentException($"'{tool}' is not a known tool.", nameof(tool));
        }

        // A cached entry is dropped when an update moved or removed the tool.
        if (_found.TryGetValue(tool, out ResolvedTool? cached) && StillExists(cached))
        {
            return cached;
        }

        ResolvedTool resolved = Resolve(tool);
        _found[tool] = resolved;
        return resolved;
    }

    private static bool StillExists(ResolvedTool tool) =>
        File.Exists(tool.FileName) && tool.PrefixArguments.All(File.Exists);

    private ResolvedTool Resolve(string tool)
    {
        // A wrong setting is reported. Using another installation instead would hide it.
        ResolvedTool? resolved = settings.Executables.TryGetValue(tool, out string? configured)
            ? ResolveConfigured(tool, configured)
            : FindInstalled(tool);
        return resolved ?? throw new ToolUnavailableException(
            tool,
            $"{tool} was not found. Install it, or set its absolute path in 'executables.{tool}'.");
    }

    private static ResolvedTool ResolveConfigured(string tool, string configured)
    {
        string path = Environment.ExpandEnvironmentVariables(configured);
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            throw new ToolUnavailableException(
                tool,
                $"The setting 'executables.{tool}' must be the absolute path of an existing file.");
        }

        path = Path.GetFullPath(path);
        if (Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return new ResolvedTool(path, []);
        }

        bool isCodexShim = tool == KnownTools.Codex
            && Path.GetFileName(path).Equals(CodexShim, StringComparison.OrdinalIgnoreCase);
        ResolvedTool? codex = isCodexShim ? ResolveCodexShim(Path.GetDirectoryName(path) ?? path) : null;
        return codex ?? throw new ToolUnavailableException(
            tool,
            $"The setting 'executables.{tool}' must name an .exe file, because scripts need a shell.");
    }

    private ResolvedTool? FindInstalled(string tool)
    {
        string? known = GetKnownLocations(tool).FirstOrDefault(File.Exists);
        if (known is not null)
        {
            return new ResolvedTool(known, []);
        }

        foreach (string directory in GetPathDirectories())
        {
            string executable = Path.Combine(directory, tool + ".exe");
            if (File.Exists(executable))
            {
                return new ResolvedTool(executable, []);
            }

            if (tool == KnownTools.Codex && ResolveCodexShim(directory) is ResolvedTool codex)
            {
                return codex;
            }
        }

        return null;
    }

    /// <summary>
    /// npm installs <c>codex.cmd</c>, which starts node.exe with a script next to it. Both are started directly here, so
    /// cmd.exe never sees the arguments. Returns null when the directory has no such installation.
    /// </summary>
    private static ResolvedTool? ResolveCodexShim(string directory)
    {
        string script = Path.Combine(directory, CodexScript);
        if (!File.Exists(Path.Combine(directory, CodexShim)) || !File.Exists(script))
        {
            return null;
        }

        string? node = GetPathDirectories()
            .Prepend(directory)
            .Select(candidate => Path.Combine(candidate, NodeExecutable))
            .FirstOrDefault(File.Exists);
        return node is null
            ? throw new ToolUnavailableException(
                KnownTools.Codex,
                "codex is installed through npm, but node.exe was not found on PATH.")
            : new ResolvedTool(node, [script]);
    }

    private IEnumerable<string> GetKnownLocations(string tool)
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return tool switch
        {
            KnownTools.Ngrok => [Path.Combine(paths.ToolsDirectory, "ngrok.exe")],
            KnownTools.Claude => [Path.Combine(profile, @".local\bin\claude.exe")],
            KnownTools.Agy => [Path.Combine(localData, @"agy\bin\agy.exe")],
            KnownTools.Git => [Path.Combine(programs, @"Git\cmd\git.exe")],
            KnownTools.Docker => [Path.Combine(programs, @"Docker\Docker\resources\bin\docker.exe")],
            KnownTools.PowerShell => [Path.Combine(programs, @"PowerShell\7\pwsh.exe")],
            _ => []
        };
    }

    /// <summary>Absolute PATH entries only. Relative entries and the working directory could hold untrusted files.</summary>
    private static IEnumerable<string> GetPathDirectories()
    {
        string workingDirectory = Path.TrimEndingDirectorySeparator(Environment.CurrentDirectory);
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        return path
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => Environment.ExpandEnvironmentVariables(entry.Trim('"')))
            .Where(Path.IsPathFullyQualified)
            .Select(entry => Path.TrimEndingDirectorySeparator(Path.GetFullPath(entry)))
            .Where(entry => !entry.Equals(workingDirectory, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }
}

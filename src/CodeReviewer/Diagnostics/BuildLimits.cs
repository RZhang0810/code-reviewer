using System.Text.RegularExpressions;

namespace CodeReviewer.Diagnostics;

/// <summary>Separates messages caused by the offline Linux container from messages about the source.</summary>
internal static class BuildLimits
{
    private const int MaxPackageNames = 10;
    private const int MaxPackageNameLength = 100;

    private static readonly Dictionary<string, BuildLimit> Codes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NU1100"] = BuildLimit.MissingPackage,
        ["NU1101"] = BuildLimit.MissingPackage,
        ["NU1102"] = BuildLimit.MissingPackage,
        ["NU1103"] = BuildLimit.MissingPackage,
        ["NU1301"] = BuildLimit.MissingPackage,

        // The exact version is not cached, so NuGet used a newer one.
        ["NU1603"] = BuildLimit.MissingPackage,
        ["NETSDK1127"] = BuildLimit.MissingPackage,
        ["NETSDK1184"] = BuildLimit.MissingPackage,

        ["NETSDK1045"] = BuildLimit.SdkVersion,
        ["CS1617"] = BuildLimit.SdkVersion,
        ["CS9057"] = BuildLimit.SdkVersion,

        ["NETSDK1100"] = BuildLimit.WindowsOnly,
        ["MSB3644"] = BuildLimit.WindowsOnly,
        ["MSB4803"] = BuildLimit.WindowsOnly,
        ["MSB4062"] = BuildLimit.WindowsOnly,
        ["MSB4278"] = BuildLimit.WindowsOnly,
        ["MSB6003"] = BuildLimit.WindowsOnly,
        ["NETSDK1004"] = BuildLimit.WindowsOnly,

        ["NETSDK1139"] = BuildLimit.MissingWorkload,
        ["NETSDK1147"] = BuildLimit.MissingWorkload,
        ["NETSDK1178"] = BuildLimit.MissingWorkload,

        ["MSB4236"] = BuildLimit.MissingSdk,
        ["MSB4166"] = BuildLimit.Resources,
        ["MSB3073"] = BuildLimit.BuildStep
    };

    private static readonly HashSet<string> MissingFileCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "CS1566", "CS2001", "MSB3030", "MSB3202", "MSB3552", "MSB4019", "MSB9008", "NU1104", "NU1105"
    };

    private static readonly (string Text, BuildLimit Limit)[] Texts =
    [
        ("No space left on device", BuildLimit.Resources),
        ("exited with code 137", BuildLimit.Resources),
        ("OutOfMemoryException", BuildLimit.Resources),
        ("Name or service not known", BuildLimit.Network),
        ("Temporary failure in name resolution", BuildLimit.Network),
        ("Resource temporarily unavailable (", BuildLimit.Network),
        ("PlatformNotSupportedException", BuildLimit.WindowsOnly),
        ("DllNotFoundException", BuildLimit.WindowsOnly)
    ];

    private static readonly Regex QuotedValue = new(
        """["'](?<value>[^"']+)["']""",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    // The wording of NU1101 to NU1103, NU1100, NETSDK1127, NETSDK1184 and NU1603, in this order.
    private static readonly Regex PackageName = new(
        """
        ^(?:Unable\ to\ find\ (?:a\ stable\ )?package\ (?<name>[\w.\-]+)
        |Unable\ to\ resolve\ '(?<name>[\w.\-]+)
        |The\ targeting\ pack\ (?<name>[\w.\-]+)
        |The\ Targeting\ Pack\ for\ FrameworkReference\ '(?<name>[\w.\-]+)
        |.*\ depends\ on\ (?<name>[\w.\-]+)\ )
        """,
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace);

    /// <summary>Returns null when the message is about the source itself.</summary>
    public static BuildLimit? Classify(BuildDiagnostic diagnostic, RepositoryFiles files)
    {
        if (MissingFileCodes.Contains(diagnostic.Code))
        {
            return ClassifyMissingFile(diagnostic, files);
        }

        if (Codes.TryGetValue(diagnostic.Code, out BuildLimit limit))
        {
            return limit;
        }

        // The oldest supported SDKs do not know the XML solution format.
        if (diagnostic.Code == "MSB4068" && diagnostic.Message.Contains("<Solution>", StringComparison.Ordinal))
        {
            return BuildLimit.SdkVersion;
        }

        foreach ((string text, BuildLimit textLimit) in Texts)
        {
            if (diagnostic.Message.Contains(text, StringComparison.Ordinal))
            {
                return textLimit;
            }
        }

        return null;
    }

    /// <summary>Explains the limits in plain sentences. Package names come from the merge request.</summary>
    public static string Describe(IReadOnlyCollection<(BuildDiagnostic Diagnostic, BuildLimit Limit)> found)
    {
        IEnumerable<string> sentences = found
            .Select(item => item.Limit)
            .Distinct()
            .Order()
            .Select(limit => limit == BuildLimit.MissingPackage
                ? DescribeMissingPackages(found.Where(item => item.Limit == limit).Select(item => item.Diagnostic))
                : Describe(limit));
        return string.Join(' ', sentences);
    }

    private static string Describe(BuildLimit limit) => limit switch
    {
        BuildLimit.PathCase =>
            "A referenced file differs from its real name only in letter case, which fails in the Linux container.",
        BuildLimit.SdkVersion => "The project needs a newer .NET SDK than the configured image has.",
        BuildLimit.MissingSdk => "MSBuild could not find a requested SDK in the configured image or local package cache.",
        BuildLimit.WindowsOnly =>
            "A project needs .NET Framework, Visual Studio or other tooling that the Linux container does not have.",
        BuildLimit.MissingWorkload => "A project needs a .NET workload that the configured image does not have.",
        BuildLimit.BuildStep => "A custom build command failed in the Linux container.",
        BuildLimit.Network => "A build step needs network access, which the container does not have.",
        BuildLimit.Resources =>
            "A build worker stopped unexpectedly or the build ran out of memory or temporary space (setting Build.MemoryMegabytes).",
        _ => throw new ArgumentOutOfRangeException(nameof(limit), limit, "This limit has no description.")
    };

    private static string DescribeMissingPackages(IEnumerable<BuildDiagnostic> diagnostics)
    {
        List<string> names = diagnostics
            .Select(diagnostic => PackageName.Match(diagnostic.Message))
            .Where(match => match.Success && match.Groups["name"].Length <= MaxPackageNameLength)
            .Select(match => match.Groups["name"].Value.TrimEnd('.'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (names.Count == 0)
        {
            return "Some NuGet packages are not in the local package cache.";
        }

        string listed = string.Join(", ", names.Take(MaxPackageNames));
        string more = names.Count > MaxPackageNames ? $" and {names.Count - MaxPackageNames} more" : string.Empty;
        return $"These NuGet packages or versions are not in the local package cache: {listed}{more}.";
    }

    private static BuildLimit? ClassifyMissingFile(BuildDiagnostic diagnostic, RepositoryFiles files)
    {
        string directory = RepositoryPath.DirectoryOf(diagnostic.Path ?? string.Empty);
        foreach (Match match in QuotedValue.Matches(diagnostic.Message))
        {
            string value = match.Groups["value"].Value.Replace('\\', '/');
            if (files.DiffersOnlyInCase(RepositoryPath.Combine(directory, value))
                || files.DiffersOnlyInCase(RepositoryPath.Combine(string.Empty, value)))
            {
                return BuildLimit.PathCase;
            }

            // When the host pack is missing, the SDK can skip creating the app host but still try to copy it.
            if (diagnostic.Code == "MSB3030"
                && (value.EndsWith("/apphost", StringComparison.Ordinal)
                    || value.EndsWith("/apphost.exe", StringComparison.Ordinal)))
            {
                return BuildLimit.MissingPackage;
            }

            // An import from the SDK or Visual Studio folders, unlike one from the repository, is a missing tool.
            if (diagnostic.Code == "MSB4019" && value.StartsWith('/'))
            {
                return BuildLimit.WindowsOnly;
            }
        }

        return null;
    }
}

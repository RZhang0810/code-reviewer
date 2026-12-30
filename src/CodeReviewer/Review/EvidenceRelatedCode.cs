using CodeReviewer.Checkout;
using CodeReviewer.Secrets;

namespace CodeReviewer.Review;

/// <summary>
/// Writes a bounded index of code that the reviewed files may affect: names they declare, other tracked files that
/// mention these names, and the projects involved. It only searches text and never builds or runs anything.
/// </summary>
internal sealed class EvidenceRelatedCode(ISourceInspector inspector, ISecretRedactor redactor)
{
    private const int MaxSourceFiles = 150;
    private const int MaxOldVersions = 60;
    private const int MaxSymbolsPerFile = 40;
    private const int MaxSymbols = 200;
    private const int MaxFileBytes = 1024 * 1024;
    private const int MaxScannedFiles = 10_000;
    private const long MaxScannedCharacters = 128L * 1024 * 1024;
    private const int MaxProjectFiles = 1000;

    private static readonly HashSet<string> DotNetProjects = new(StringComparer.OrdinalIgnoreCase)
    {
        ".csproj", ".fsproj", ".vbproj"
    };

    private static readonly HashSet<string> OtherProjects = new(StringComparer.OrdinalIgnoreCase)
    {
        "build.gradle", "build.gradle.kts", "Cargo.toml", "composer.json", "Gemfile", "go.mod", "package.json", "pom.xml",
        "pyproject.toml"
    };

    public async Task WriteAsync(
        EvidenceWriter writer,
        EvidenceSources sources,
        IReadOnlyList<string> headFiles,
        CancellationToken cancellationToken)
    {
        EvidenceText text = new(redactor);
        text.Line("A plain text search over tracked files at the head commit. It is a starting point and not complete:");
        text.Line("names can be ambiguous, and dynamic use, generated code and other repositories are not covered.");
        await WriteProjectsAsync(text, sources, headFiles, cancellationToken);

        Dictionary<string, EvidenceSymbol> symbols = await CollectSymbolsAsync(sources, cancellationToken);
        if (symbols.Count == 0)
        {
            text.Section("Names");
            text.Line("No declarations were recognized in the files in scope.");
        }
        else
        {
            await ScanAsync(text, sources, headFiles, symbols, cancellationToken);
            WriteSymbols(text, symbols);
        }

        await writer.WriteTextAsync(
            "related-code",
            "Index of related code: projects, names declared in the files in scope and other files that mention them",
            text,
            cancellationToken);
    }

    private async Task<Dictionary<string, EvidenceSymbol>> CollectSymbolsAsync(
        EvidenceSources sources,
        CancellationToken cancellationToken)
    {
        Dictionary<string, EvidenceSymbol> symbols = new(StringComparer.Ordinal);
        int oldVersions = 0;
        foreach (ChangedFile file in sources.Scope.Files.Where(file => EvidenceDeclarations.Supports(file.Path)).Take(MaxSourceFiles))
        {
            List<EvidenceDeclaration> current = file.Kind == ChangeKind.Deleted
                ? []
                : Parse(await ReadHeadAsync(sources, file.Path, cancellationToken));
            if (file.Kind != ChangeKind.Added && oldVersions++ < MaxOldVersions)
            {
                string? old = await inspector.ReadFileAsync(
                    sources.Lease,
                    sources.Scope.Changes.FromSha,
                    file.OldPath.Length > 0 ? file.OldPath : file.Path,
                    MaxFileBytes,
                    cancellationToken);
                AddRemoved(symbols, file.Path, Parse(old), current);
            }

            AddTouched(symbols, sources.Scope.Changes, file.Path, current);
        }

        return symbols;
    }

    private static List<EvidenceDeclaration> Parse(string? text) => text is null ? [] : EvidenceDeclarations.Find(text);

    private static Task<string?> ReadHeadAsync(EvidenceSources sources, string path, CancellationToken cancellationToken) =>
        EvidenceSourceReader.ReadAsync(sources.Lease.Layout.SourceDirectory, path, MaxFileBytes, cancellationToken);

    /// <summary>Remaining mentions of a removed or renamed declaration are likely mistakes, so these come first.</summary>
    private static void AddRemoved(
        Dictionary<string, EvidenceSymbol> symbols,
        string path,
        List<EvidenceDeclaration> old,
        List<EvidenceDeclaration> current)
    {
        HashSet<string> remaining = current.Select(declaration => declaration.Name).ToHashSet(StringComparer.Ordinal);
        foreach (string name in old.Select(declaration => declaration.Name)
            .Where(name => !remaining.Contains(name))
            .Distinct(StringComparer.Ordinal)
            .Take(MaxSymbolsPerFile))
        {
            Add(symbols, name, path, "(no longer declared here)");
        }
    }

    /// <summary>Adds every type of the file and each member whose declaration or body a hunk touches.</summary>
    private static void AddTouched(
        Dictionary<string, EvidenceSymbol> symbols,
        ChangeSet changes,
        string path,
        List<EvidenceDeclaration> declarations)
    {
        HashSet<EvidenceDeclaration> touched = declarations.Where(declaration => declaration.IsType).ToHashSet();
        IEnumerable<int> changedLines = changes.HunkLines.GetValueOrDefault(path, [])
            .Select(line => line.NewLine)
            .OfType<int>()
            .Order();
        int next = 0;
        foreach (int line in changedLines)
        {
            while (next < declarations.Count && declarations[next].Line <= line)
            {
                next++;
            }

            if (next > 0)
            {
                touched.Add(declarations[next - 1]);
            }
        }

        foreach (EvidenceDeclaration declaration in touched
            .OrderByDescending(declaration => declaration.IsType)
            .ThenBy(declaration => declaration.Line)
            .Take(MaxSymbolsPerFile))
        {
            Add(symbols, declaration.Name, path, $"line {declaration.Line}");
        }
    }

    private static void Add(Dictionary<string, EvidenceSymbol> symbols, string name, string path, string description)
    {
        if (!symbols.TryGetValue(name, out EvidenceSymbol? symbol))
        {
            if (symbols.Count >= MaxSymbols)
            {
                return;
            }

            symbol = new EvidenceSymbol(name);
            symbols.Add(name, symbol);
        }

        symbol.AddDeclaration(path, description);
    }

    /// <summary>Files of the changed languages come first, so a limit cuts the least relevant ones.</summary>
    private static async Task ScanAsync(
        EvidenceText text,
        EvidenceSources sources,
        IReadOnlyList<string> headFiles,
        Dictionary<string, EvidenceSymbol> symbols,
        CancellationToken cancellationToken)
    {
        HashSet<string> extensions = sources.Scope.Files
            .Select(file => Path.GetExtension(file.Path))
            .Where(extension => extension.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<string> ordered = headFiles
            .OrderByDescending(path => extensions.Contains(Path.GetExtension(path)))
            .ThenBy(path => path, StringComparer.Ordinal)
            .ToList();
        int searched = 0;
        int visited = 0;
        long characters = 0;
        foreach (string path in ordered)
        {
            if (visited >= MaxScannedFiles || characters >= MaxScannedCharacters)
            {
                break;
            }

            cancellationToken.ThrowIfCancellationRequested();
            visited++;
            if (await ReadHeadAsync(sources, path, cancellationToken) is string content)
            {
                searched++;
                characters += content.Length;
                Scan(path, content, symbols);
            }
        }

        text.Section("Limits");
        text.Line($"Searched {searched} of {ordered.Count} tracked files for {symbols.Count} names (at most {MaxSymbols}).");
        text.Line($"Binary files, links and files over {MaxFileBytes / 1024} KB are skipped. Names come from at most {MaxSourceFiles} files in scope.");
    }

    private static void Scan(string path, string content, Dictionary<string, EvidenceSymbol> symbols)
    {
        Dictionary<string, EvidenceSymbol>.AlternateLookup<ReadOnlySpan<char>> lookup =
            symbols.GetAlternateLookup<ReadOnlySpan<char>>();
        bool hyphenated = Path.GetExtension(path).StartsWith(".ps", StringComparison.OrdinalIgnoreCase);
        int line = 1;
        int index = 0;
        while (index < content.Length)
        {
            char character = content[index];
            if (!char.IsLetter(character) && character != '_')
            {
                line += character == '\n' ? 1 : 0;
                index++;
                continue;
            }

            int start = index;
            while (index < content.Length && IsNamePart(content[index], hyphenated))
            {
                index++;
            }

            if (lookup.TryGetValue(content.AsSpan(start, index - start).TrimEnd('-'), out EvidenceSymbol? symbol))
            {
                symbol.AddMention(path, line);
            }
        }
    }

    private static bool IsNamePart(char character, bool hyphenated) =>
        char.IsLetterOrDigit(character) || character == '_' || (hyphenated && character == '-');

    private static void WriteSymbols(EvidenceText text, Dictionary<string, EvidenceSymbol> symbols)
    {
        foreach (EvidenceSymbol symbol in symbols.Values.Where(symbol => symbol.MentioningFiles > 0))
        {
            text.Section($"Name: {symbol.Name}");
            text.Line("Declared in:");
            text.Items(symbol.Declarations);
            text.Line(symbol.MentioningFiles > symbol.Mentions.Count
                ? $"Mentioned in {symbol.MentioningFiles} other files, first {symbol.Mentions.Count}:"
                : "Mentioned in other files:");
            text.Items(symbol.Mentions);
        }

        List<string> unmentioned = symbols.Values
            .Where(symbol => symbol.MentioningFiles == 0)
            .Select(symbol => $"{symbol.Name}: {string.Join("; ", symbol.Declarations)}")
            .ToList();
        if (unmentioned.Count > 0)
        {
            text.Section("Names without a mention in another searched file");
            text.Items(unmentioned);
        }
    }

    private async Task WriteProjectsAsync(
        EvidenceText text,
        EvidenceSources sources,
        IReadOnlyList<string> headFiles,
        CancellationToken cancellationToken)
    {
        List<string> projects = headFiles
            .Where(IsProject)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Take(MaxProjectFiles)
            .ToList();
        ILookup<string, string> byFolder = projects.ToLookup(Folder, StringComparer.Ordinal);
        Dictionary<string, int> affected = new(StringComparer.Ordinal);
        foreach (ChangedFile file in sources.Scope.Files)
        {
            foreach (string project in FindNearest(file.Path, byFolder))
            {
                affected[project] = affected.GetValueOrDefault(project) + 1;
            }
        }

        if (affected.Count == 0)
        {
            return;
        }

        List<(string Path, string Content)> dotNet = [];
        foreach (string path in affected.Keys.Any(IsDotNet) ? projects.Where(IsDotNet) : [])
        {
            if (await ReadHeadAsync(sources, path, cancellationToken) is string content)
            {
                dotNet.Add((path, content));
            }
        }

        text.Section("Projects with files in scope");
        foreach ((string project, int count) in affected.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            text.Items([$"{project} ({count} files in scope)"]);
            if (IsDotNet(project))
            {
                string name = project[(project.LastIndexOf('/') + 1)..];
                text.Items(dotNet
                    .Where(other => other.Path != project && other.Content.Contains(name, StringComparison.OrdinalIgnoreCase))
                    .Select(other => $"  referenced by {other.Path}"));
            }
        }
    }

    private static IEnumerable<string> FindNearest(string path, ILookup<string, string> projectsByFolder)
    {
        string folder = path;
        do
        {
            folder = Folder(folder);
            if (projectsByFolder.Contains(folder))
            {
                return projectsByFolder[folder];
            }
        }
        while (folder.Length > 0);

        return [];
    }

    private static bool IsProject(string path) =>
        IsDotNet(path) || OtherProjects.Contains(path[(path.LastIndexOf('/') + 1)..]);

    private static bool IsDotNet(string path) => DotNetProjects.Contains(Path.GetExtension(path));

    private static string Folder(string path)
    {
        int separator = path.LastIndexOf('/');
        return separator < 0 ? string.Empty : path[..separator];
    }
}

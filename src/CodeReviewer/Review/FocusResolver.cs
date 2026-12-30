using System.Text;
using System.Text.RegularExpressions;
using CodeReviewer.Checkout;

namespace CodeReviewer.Review;

/// <summary>
/// Finds the changed files that a focus request names: paths, globs, folders, file names, and projects or types that
/// appear in a path. A term that looks like a path or a type decides on its own. Plain words decide only when every
/// one of them matches, because an ordinary sentence may contain a folder name by accident.
/// </summary>
internal static partial class FocusResolver
{
    private const int MaxTextLength = 4000;
    private const int MaxTermLength = 500;
    private const string TrimmedCharacters = "()[]{}<>!?:;,'\"`“”‘’";

    private static readonly HashSet<string> FillerWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "all", "an", "and", "area", "at", "by", "change", "changed", "changes", "check", "class", "code",
        "component", "directory", "especially", "file", "files", "focus", "folder", "folders", "for", "from", "in",
        "just", "look", "module", "new", "of", "on", "only", "or", "part", "please", "project", "review", "section",
        "the", "to", "with"
    };

    public static FocusMatch Resolve(string? focus, IReadOnlyList<ChangedFile> files)
    {
        string text = (focus ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return new FocusMatch([], [], [], []);
        }

        // A path may contain spaces, so the whole text is tried before it is split.
        List<ChangedFile> whole = FindByPath(text, files);
        if (whole.Count > 0)
        {
            return new FocusMatch(whole, [text], [], []);
        }

        (List<string> pathTerms, List<string> words) = Split(text);
        List<string> matched = [];
        List<string> unmatched = [];
        HashSet<ChangedFile> named = [];
        foreach (string term in pathTerms)
        {
            List<ChangedFile> found = FindByPath(term, files);
            (found.Count > 0 ? matched : unmatched).Add(term);
            named.UnionWith(found);
        }

        return named.Count > 0
            ? new FocusMatch(InOrder(files, named), matched, unmatched, [])
            : ResolveWords(words, unmatched, files);
    }

    private static FocusMatch ResolveWords(
        List<string> words,
        List<string> unmatchedPaths,
        IReadOnlyList<ChangedFile> files)
    {
        List<string> significant = words.Where(word => word.Length > 1 && !FillerWords.Contains(word)).ToList();
        if (significant.Count == 0)
        {
            return new FocusMatch([], [], unmatchedPaths, []);
        }

        string phrase = string.Join(' ', significant);
        List<ChangedFile> byPhrase = FindByName(phrase, files);
        if (byPhrase.Count > 0 && unmatchedPaths.Count == 0)
        {
            return new FocusMatch(byPhrase, [phrase], [], []);
        }

        bool everyWordMatched = unmatchedPaths.Count == 0;
        HashSet<ChangedFile> found = [];
        foreach (string word in significant)
        {
            List<ChangedFile> byWord = FindByName(word, files);
            everyWordMatched &= byWord.Count > 0;
            found.UnionWith(byWord);
        }

        List<ChangedFile> result = InOrder(files, found);
        return everyWordMatched
            ? new FocusMatch(result, significant, [], [])
            : new FocusMatch([], [], unmatchedPaths, result);
    }

    private static (List<string> PathTerms, List<string> Words) Split(string text)
    {
        List<string> pathTerms = [];
        List<string> words = [];
        string bounded = text.Length > MaxTextLength ? text[..MaxTextLength] : text;
        foreach (Match match in TermPattern().Matches(bounded))
        {
            Group quoted = match.Groups["quoted"];
            string term = quoted.Success ? quoted.Value.Trim() : TrimWord(match.Value);
            if (term.Length == 0)
            {
                continue;
            }

            (quoted.Success || LooksLikePath(term) ? pathTerms : words).Add(term);
        }

        return (pathTerms, words);
    }

    private static string TrimWord(string word)
    {
        string trimmed = word.Trim(TrimmedCharacters.ToCharArray()).TrimEnd('.');
        return trimmed.Trim(TrimmedCharacters.ToCharArray());
    }

    /// <summary>True for separators, globs, dots and mixed-case identifiers such as <c>ReviewJob</c>.</summary>
    private static bool LooksLikePath(string term)
    {
        if (term.AsSpan().IndexOfAny(@"/\*?._") >= 0)
        {
            return true;
        }

        for (int index = 1; index < term.Length; index++)
        {
            if (char.IsUpper(term[index]) && char.IsLower(term[index - 1]))
            {
                return true;
            }
        }

        return false;
    }

    private static List<ChangedFile> FindByPath(string term, IReadOnlyList<ChangedFile> files)
    {
        string value = NormalizePath(term);
        if (value.Length is 0 or > MaxTermLength)
        {
            return [];
        }

        if (value.AsSpan().IndexOfAny('*', '?') >= 0)
        {
            Regex glob = CreateGlob(value);
            bool nameOnly = !value.Contains('/');
            return Find(files, path => glob.IsMatch(nameOnly ? FileName(path) : path));
        }

        List<ChangedFile> found = Find(files, path => MatchesPath(path, value));
        return found.Count > 0 ? found : FindByQualifiedName(value, files);
    }

    private static bool MatchesPath(string path, string value)
    {
        if ($"/{path}/".Contains($"/{value}/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (value.Contains('/'))
        {
            return false;
        }

        string name = FileName(path);
        return Stems(name).Contains(value, StringComparer.OrdinalIgnoreCase)
            || (value[0] == '.' && name.EndsWith(value, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Resolves <c>Namespace.Type</c> and <c>Type.Member</c> through the file named after the type.</summary>
    private static List<ChangedFile> FindByQualifiedName(string value, IReadOnlyList<ChangedFile> files)
    {
        string[] parts = value.Split('.');
        if (value.Contains('/') || parts.Length < 2 || parts.Any(part => part.Length == 0 || !char.IsUpper(part[0])))
        {
            return [];
        }

        string asFolders = string.Join('/', parts);
        List<ChangedFile> found = Find(files, path => MatchesPath(path, asFolders));
        for (int index = parts.Length - 1; found.Count == 0 && index >= parts.Length - 2; index--)
        {
            string type = parts[index];
            found = Find(files, path => Stems(FileName(path)).Contains(type, StringComparer.OrdinalIgnoreCase));
        }

        return found;
    }

    /// <summary>Matches a word or phrase to a whole folder name, file name or file stem, ignoring case and separators.</summary>
    private static List<ChangedFile> FindByName(string phrase, IReadOnlyList<ChangedFile> files)
    {
        string wanted = Squash(phrase);
        if (wanted.Length < 2)
        {
            return [];
        }

        return Find(files, path => path.Split('/')
            .Concat(Stems(FileName(path)))
            .Any(name => string.Equals(Squash(name), wanted, StringComparison.OrdinalIgnoreCase)));
    }

    private static List<ChangedFile> Find(IReadOnlyList<ChangedFile> files, Func<string, bool> matches) =>
        files.Where(file => Paths(file).Any(matches)).ToList();

    private static IEnumerable<string> Paths(ChangedFile file)
    {
        yield return file.Path;
        if (file.OldPath.Length > 0 && !string.Equals(file.OldPath, file.Path, StringComparison.Ordinal))
        {
            yield return file.OldPath;
        }
    }

    private static List<ChangedFile> InOrder(IReadOnlyList<ChangedFile> files, HashSet<ChangedFile> selected) =>
        files.Where(selected.Contains).ToList();

    private static string NormalizePath(string term)
    {
        string value = LineSuffixPattern().Replace(term.Trim().Replace('\\', '/'), string.Empty);
        while (value.StartsWith("./", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        return value.Trim('/');
    }

    private static string FileName(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary>For <c>Page.razor.cs</c> returns both <c>Page.razor</c> and <c>Page</c>.</summary>
    private static IEnumerable<string> Stems(string fileName)
    {
        int last = fileName.LastIndexOf('.');
        if (last <= 0)
        {
            yield break;
        }

        yield return fileName[..last];
        int first = fileName.IndexOf('.', 1);
        if (first < last)
        {
            yield return fileName[..first];
        }
    }

    private static string Squash(string value)
    {
        StringBuilder result = new(value.Length);
        foreach (char character in value.Where(char.IsLetterOrDigit))
        {
            result.Append(character);
        }

        return result.ToString();
    }

    private static Regex CreateGlob(string glob)
    {
        StringBuilder pattern = new("^");
        for (int index = 0; index < glob.Length; index++)
        {
            char character = glob[index];
            bool doubled = character == '*' && index + 1 < glob.Length && glob[index + 1] == '*';
            if (doubled && index + 2 < glob.Length && glob[index + 2] == '/')
            {
                pattern.Append("(?:.*/)?");
                index += 2;
            }
            else if (doubled)
            {
                pattern.Append(".*");
                index++;
            }
            else
            {
                pattern.Append(character switch
                {
                    '*' => "[^/]*",
                    '?' => "[^/]",
                    _ => Regex.Escape(character.ToString())
                });
            }
        }

        // A folder glob such as "src/*/Api" also covers the files below that folder.
        pattern.Append("(?:/.*)?$");
        return new Regex(
            pattern.ToString(),
            RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    [GeneratedRegex("\"(?<quoted>[^\"]+)\"|`(?<quoted>[^`]+)`|[^\\s,;\"`]+", RegexOptions.CultureInvariant)]
    private static partial Regex TermPattern();

    [GeneratedRegex(@"(?::\d+(?:[-:]\d+)?|#L\d+(?:-L?\d+)?)$", RegexOptions.CultureInvariant)]
    private static partial Regex LineSuffixPattern();
}

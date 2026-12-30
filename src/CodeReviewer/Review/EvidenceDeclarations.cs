using System.Text.RegularExpressions;

namespace CodeReviewer.Review;

/// <summary>
/// Recognizes declarations in common languages line by line. It is a hint for finding related code, not a parser, so a
/// missed or extra name is acceptable. The patterns run in linear time because the source is untrusted.
/// </summary>
internal static class EvidenceDeclarations
{
    private const int MinNameLength = 3;
    private const int MaxLineLength = 1000;
    private const RegexOptions Options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    private static readonly HashSet<string> CodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".c", ".cc", ".cjs", ".cpp", ".cs", ".cshtml", ".fs", ".go", ".h", ".hpp", ".java", ".js", ".jsx", ".kt", ".mjs",
        ".php", ".proto", ".ps1", ".psm1", ".py", ".razor", ".rb", ".rs", ".scala", ".sql", ".svelte", ".swift", ".ts",
        ".tsx", ".vb", ".vue"
    };

    private static readonly string[] CommentStarts = ["//", "/*", "*", "#", "--", "<!--", "'"];

    /// <summary>Words that make <c>word Name(</c> a statement instead of a declaration.</summary>
    private static readonly HashSet<string> StatementWords = new(StringComparer.Ordinal)
    {
        "and", "as", "assert", "await", "case", "do", "echo", "elif", "else", "from", "goto", "if", "in", "is", "let",
        "new", "not", "or", "print", "return", "select", "throw", "typeof", "using", "var", "when", "where", "while", "yield"
    };

    private static readonly HashSet<string> IgnoredNames = new(StringComparer.Ordinal)
    {
        "Dispose", "DisposeAsync", "Equals", "GetHashCode", "Main", "ToString", "catch", "class", "constructor", "for",
        "foreach", "get", "if", "init", "lock", "main", "return", "set", "switch", "this", "using", "while"
    };

    private static readonly Regex TypePattern = new(
        @"^\s*(?:(?:export|default|public|private|protected|friend|internal|static|sealed|abstract|partial|readonly|ref|file|final|open|data|declare|unsafe|pub)\s+)*"
        + @"(?:class|interface|struct|record\s+struct|record\s+class|record|enum|trait|protocol|message|service|type)\s+(?<name>[A-Za-z_]\w*)",
        Options | RegexOptions.IgnoreCase);

    private static readonly Regex FunctionPattern = new(
        @"^\s*(?:(?:export|default|pub|async|public|private|protected|internal|static|override|inline|local|create|or|alter|replace)\s+)*"
        + @"(?:def|func|function|fn|fun|sub|procedure|proc|table|view)\s+(?:\([^)]*\)\s*)?(?:\[?\w+\]?\.)?\[?(?<name>[A-Za-z_][\w-]*)",
        Options | RegexOptions.IgnoreCase);

    private static readonly Regex MemberPattern = new(
        @"^\s*(?:(?:export|public|protected|internal|static|virtual|override|abstract|sealed|async|extern|unsafe|partial|readonly|required|final|synchronized)\s+)+"
        + @"[^=;{}]*?\b(?<name>[A-Za-z_]\w*)\s*(?:<[^>()]*>)?\s*(?:[({=;]|$)",
        Options);

    private static readonly Regex SignaturePattern = new(
        @"^\s+(?<type>[A-Za-z_][\w<>\[\],.?*&:]*)\s+(?<name>[A-Za-z_]\w*)\s*(?:<[^>()]*>)?\s*\(",
        Options);

    public static bool Supports(string path) => CodeExtensions.Contains(Path.GetExtension(path));

    /// <summary>Returns declarations in line order.</summary>
    public static List<EvidenceDeclaration> Find(string text)
    {
        List<EvidenceDeclaration> result = [];
        ReadOnlySpan<char> span = text;
        int number = 0;
        foreach (Range range in span.Split('\n'))
        {
            number++;
            ReadOnlySpan<char> raw = span[range].TrimEnd('\r');
            if (raw.Length > MaxLineLength || IsCommentOrBlank(raw))
            {
                continue;
            }

            if (Parse(raw.ToString()) is (string name, bool isType) && name.Length >= MinNameLength && !IgnoredNames.Contains(name))
            {
                result.Add(new EvidenceDeclaration(name, number, isType));
            }
        }

        return result;
    }

    private static (string Name, bool IsType)? Parse(string line)
    {
        if (TypePattern.Match(line) is { Success: true } type)
        {
            return (type.Groups["name"].Value, true);
        }

        if (FunctionPattern.Match(line) is { Success: true } function)
        {
            return (function.Groups["name"].Value.TrimEnd('-'), false);
        }

        if (MemberPattern.Match(line) is { Success: true } member)
        {
            return (member.Groups["name"].Value, false);
        }

        return SignaturePattern.Match(line) is { Success: true } signature
            && !StatementWords.Contains(signature.Groups["type"].Value)
                ? (signature.Groups["name"].Value, false)
                : null;
    }

    private static bool IsCommentOrBlank(ReadOnlySpan<char> line)
    {
        ReadOnlySpan<char> trimmed = line.TrimStart();
        if (trimmed.IsEmpty)
        {
            return true;
        }

        foreach (string start in CommentStarts)
        {
            if (trimmed.StartsWith(start, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

namespace CodeReviewer.Review;

/// <summary>A name declared in the reviewed files and where other files mention it.</summary>
internal sealed class EvidenceSymbol(string name)
{
    private const int MaxListedFiles = 12;

    private readonly List<string> _declarations = [];
    private readonly HashSet<string> _declaringFiles = new(StringComparer.Ordinal);
    private readonly List<string> _mentions = [];
    private string? _currentFile;

    public string Name { get; } = name;
    public IReadOnlyList<string> Declarations => _declarations;

    /// <summary>The first files that mention the name, each with the line of its first mention.</summary>
    public IReadOnlyList<string> Mentions => _mentions;

    /// <summary>How many other files mention the name, including those not listed.</summary>
    public int MentioningFiles { get; private set; }

    public void AddDeclaration(string path, string description)
    {
        _declaringFiles.Add(path);
        _declarations.Add($"{path} {description}");
    }

    /// <summary>Records a mention. The caller scans one file at a time.</summary>
    public void AddMention(string path, int line)
    {
        if (string.Equals(_currentFile, path, StringComparison.Ordinal) || _declaringFiles.Contains(path))
        {
            return;
        }

        _currentFile = path;
        MentioningFiles++;
        if (_mentions.Count < MaxListedFiles)
        {
            _mentions.Add($"{path} line {line}");
        }
    }
}

namespace CodeReviewer.Review;

/// <summary>Cleans the text fields of one model object and collects precise problems for a correction request.</summary>
internal sealed class FieldReader(ModelTextCleaner text)
{
    public const int LongText = 4000;
    public const int ShortText = 300;

    private readonly List<string> _problems = [];

    public bool IsValid => _problems.Count == 0;

    public string Problem => string.Join(' ', _problems);

    public string Required(string name, string? value, int maxLength = LongText)
    {
        string cleaned = text.Clean(value);
        if (cleaned.Length == 0)
        {
            Fail($"`{name}` is empty.");
        }

        CheckLength(name, cleaned, maxLength);
        return cleaned;
    }

    public string? Optional(string name, string? value, int maxLength = LongText)
    {
        string? cleaned = text.CleanOptional(value);
        CheckLength(name, cleaned, maxLength);
        return cleaned;
    }

    public void Fail(string problem) => _problems.Add(problem);

    private void CheckLength(string name, string? value, int maxLength)
    {
        if (value?.Length > maxLength)
        {
            Fail($"`{name}` has {value.Length} characters. The limit is {maxLength}.");
        }
    }
}

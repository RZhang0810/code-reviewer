namespace CodeReviewer.Configuration;

/// <summary>Loads, validates and saves the local settings file.</summary>
public interface ISettingsStore
{
    /// <summary>Reads the file. A missing file returns defaults; malformed JSON throws <see cref="InvalidDataException"/> without echoing content.</summary>
    ReviewerSettings Load();

    /// <summary>Atomically replaces the file and keeps it readable only by the current Windows account.</summary>
    void Save(ReviewerSettings settings);

    /// <summary>Checks values, references and duplicate or ambiguous mappings. It never contacts GitLab.</summary>
    IReadOnlyList<SettingsProblem> Validate(ReviewerSettings settings);
}

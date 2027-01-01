using System.Reflection;

namespace CodeReviewer.Review;

/// <summary>Versioned prompts and JSON Schemas embedded in the application.</summary>
public static class PromptLibrary
{
    /// <summary>Change this whenever a prompt or schema changes. It is stored with every job.</summary>
    public const string Version = "7";

    /// <summary>Reads an embedded file from <c>Prompts</c>, for example <c>reviewer.md</c> or <c>Schemas.reviewer.json</c>.</summary>
    public static string Read(string name)
    {
        Assembly assembly = typeof(PromptLibrary).Assembly;
        string resource = $"CodeReviewer.Prompts.{name}";
        using Stream stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Embedded prompt '{name}' is missing.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}

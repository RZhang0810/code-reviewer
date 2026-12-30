using System.Reflection;

namespace CodeReviewer.Diagnostics;

/// <summary>Writes the trusted helper files that are built into this application.</summary>
internal static class EmbeddedScript
{
    public static async Task WriteAsync(string name, string destination, CancellationToken cancellationToken)
    {
        string resource = $"CodeReviewer.Diagnostics.Scripts.{name}";
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The embedded file '{resource}' is missing.");
        using StreamReader reader = new(stream);
        string content = await reader.ReadToEndAsync(cancellationToken);

        // The container's shell rejects Windows line endings, whatever the build machine checked out.
        await File.WriteAllTextAsync(destination, content.ReplaceLineEndings("\n"), cancellationToken);
    }
}

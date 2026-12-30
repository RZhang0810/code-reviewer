using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace CodeReviewer.Persistence;

/// <summary>One embedded schema change.</summary>
internal sealed record DatabaseMigration(string Name, string Script, string Checksum)
{
    private const string ResourcePrefix = "CodeReviewer.Persistence.Migrations.";

    /// <summary>All migrations of this build in the order they must run.</summary>
    public static IReadOnlyList<DatabaseMigration> LoadAll()
    {
        Assembly assembly = typeof(DatabaseMigration).Assembly;
        return assembly.GetManifestResourceNames()
            .Where(resource => resource.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(resource => Load(assembly, resource))
            .ToList();
    }

    private static DatabaseMigration Load(Assembly assembly, string resource)
    {
        using Stream stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The embedded migration '{resource}' is missing.");
        using StreamReader reader = new(stream, Encoding.UTF8);

        // A checkout may change line endings, which must not look like a changed migration.
        string script = reader.ReadToEnd().ReplaceLineEndings("\n");
        string checksum = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(script)));
        return new DatabaseMigration(resource[ResourcePrefix.Length..], script, checksum);
    }
}

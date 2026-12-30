using System.Text.Json.Nodes;

namespace CodeReviewer.Review;

/// <summary>The embedded JSON Schemas without whitespace, because two of the CLIs take them as an argument.</summary>
internal static class ReviewSchemas
{
    private static readonly Lazy<string> ReviewerSchema = new(() => Load("Schemas.reviewer.json"));
    private static readonly Lazy<string> VerifierSchema = new(() => Load("Schemas.verifier.json"));
    private static readonly Lazy<string> RecheckSchema = new(() => Load("Schemas.recheck.json"));

    public static string Reviewer => ReviewerSchema.Value;
    public static string Verifier => VerifierSchema.Value;
    public static string Recheck => RecheckSchema.Value;

    private static string Load(string name)
    {
        JsonNode schema = JsonNode.Parse(PromptLibrary.Read(name))
            ?? throw new InvalidOperationException($"Embedded schema '{name}' is empty.");
        return schema.ToJsonString();
    }
}

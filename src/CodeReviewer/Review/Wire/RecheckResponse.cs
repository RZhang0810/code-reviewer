using System.Text.Json;

namespace CodeReviewer.Review.Wire;

internal sealed record RecheckResponse
{
    public required int SchemaVersion { get; init; }
    public required string Revision { get; init; }
    public required IReadOnlyList<JsonElement> Results { get; init; }
}

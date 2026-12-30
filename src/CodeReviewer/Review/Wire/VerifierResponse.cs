using System.Text.Json;

namespace CodeReviewer.Review.Wire;

/// <summary>One answer of a verifier. Decisions are read one by one, so a malformed one does not lose the others.</summary>
internal sealed record VerifierResponse
{
    public required int SchemaVersion { get; init; }
    public required string Revision { get; init; }
    public required IReadOnlyList<JsonElement> Decisions { get; init; }
    public required WireMetadata Metadata { get; init; }
}

namespace CodeReviewer.Domain;

/// <summary>Whether the title and description describe the complete change. Null values mean not verified.</summary>
public sealed record MetadataAssessment(
    bool? TitleAccurate,
    bool? DescriptionAccurate,
    string Evidence,
    string? ProposedTitle,
    string? ProposedDescription)
{
    public static MetadataAssessment NotVerified { get; } = new(null, null, string.Empty, null, null);
}

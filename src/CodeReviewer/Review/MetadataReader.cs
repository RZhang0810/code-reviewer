using CodeReviewer.Review.Wire;

namespace CodeReviewer.Review;

/// <summary>Validates a title and description assessment and applies the rule that only inaccurate text is corrected.</summary>
internal static class MetadataReader
{
    /// <summary>GitLab's limit for a merge request title.</summary>
    private const int MaxTitleLength = 255;
    private const int MaxDescriptionLength = 8000;

    /// <summary>Returns null and records the problems when the assessment cannot be used.</summary>
    public static MetadataAssessment? Read(WireMetadata metadata, FieldReader fields, bool allowUndecided = false)
    {
        if (!allowUndecided && (metadata.TitleAccurate is null || metadata.DescriptionAccurate is null))
        {
            fields.Fail("`titleAccurate` and `descriptionAccurate` must both be decided.");
        }

        string evidence = fields.Required("evidence", metadata.Evidence);
        string? title = fields.Optional("proposedTitle", metadata.ProposedTitle, MaxTitleLength);
        string? description = fields.Optional("proposedDescription", metadata.ProposedDescription, MaxDescriptionLength);
        return fields.IsValid
            ? new MetadataAssessment(
                metadata.TitleAccurate,
                metadata.DescriptionAccurate,
                evidence,
                metadata.TitleAccurate == false ? title : null,
                metadata.DescriptionAccurate == false ? description : null)
            : null;
    }
}

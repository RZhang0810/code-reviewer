namespace CodeReviewer.Review;

public static class PreparationServices
{
    public static IServiceCollection AddPreparation(this IServiceCollection services)
    {
        services.AddSingleton<IRevisionReader, RevisionReader>();
        services.AddSingleton<IReviewPreparer, ReviewPreparer>();
        services.AddSingleton<ScopeResolver>();
        services.AddSingleton<EvidenceBuilder>();
        services.AddSingleton<EvidencePatchWriter>();
        services.AddSingleton<EvidenceGuidance>();
        services.AddSingleton<EvidenceRelatedCode>();
        services.AddSingleton<DiscussionEvidence>();
        services.AddSingleton<ReviewFacts>();
        return services;
    }
}

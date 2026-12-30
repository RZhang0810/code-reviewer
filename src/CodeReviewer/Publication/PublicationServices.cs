namespace CodeReviewer.Publication;

public static class PublicationServices
{
    public static IServiceCollection AddPublication(this IServiceCollection services)
    {
        services.AddSingleton<PublicText>();
        services.AddSingleton<MergeRequestLocks>();
        services.AddSingleton<RevisionGuard>();
        services.AddSingleton<NoteDelivery>();

        services.AddSingleton<ICiEvaluator, CiEvaluator>();
        services.AddSingleton<MergeRequestSnapshotReader>();
        services.AddSingleton<ApprovalPublisher>();

        services.AddSingleton<FindingRenderer>();
        services.AddSingleton<CoverageRenderer>();
        services.AddSingleton<SummaryRenderer>();

        services.AddSingleton<SummaryPublisher>();
        services.AddSingleton<FindingPublisher>();
        services.AddSingleton<RecheckPublisher>();
        services.AddSingleton<ReactionPublisher>();
        services.AddSingleton<IReviewPublisher, ReviewPublisher>();
        return services;
    }
}

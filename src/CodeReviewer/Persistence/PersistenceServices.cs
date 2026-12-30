namespace CodeReviewer.Persistence;

public static class PersistenceServices
{
    public static IServiceCollection AddPersistence(this IServiceCollection services)
    {
        services.AddSingleton<IDatabase, SqliteDatabase>();
        services.AddSingleton<BuildBaselineStore>();
        services.AddSingleton<IInboxStore, InboxStore>();
        services.AddSingleton<IJobStore, JobStore>();
        services.AddSingleton<IReviewStore, ReviewStore>();
        services.AddSingleton<RecheckStore>();
        services.AddSingleton<ApprovalStore>();
        services.AddSingleton<MergeStore>();
        services.AddSingleton<IPublicationStore, PublicationStore>();
        services.AddSingleton<ISessionStore, SessionStore>();
        services.AddSingleton<ITrackingStore, TrackingStore>();
        services.AddSingleton<OverviewStore>();
        return services;
    }
}

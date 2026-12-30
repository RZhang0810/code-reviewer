namespace CodeReviewer.Recovery;

public static class RecoveryServices
{
    public static IServiceCollection AddRecovery(this IServiceCollection services)
    {
        services.AddSingleton<ActiveJobs>();
        services.AddSingleton<ProblemLog>();

        services.AddSingleton<ReviewJobRunner>();
        services.AddSingleton<JobSettlement>();

        services.AddSingleton<IMergeRequestRefresher, MergeRequestRefresher>();
        services.AddSingleton<MissedUpdateRecovery>();
        services.AddSingleton<WebhookHealthCheck>();
        services.AddSingleton<ProjectReconciler>();
        services.AddSingleton<EvidenceCleaner>();

        services.AddHostedService<StartupRecovery>();
        services.AddHostedService<ProjectActivationWorker>();
        services.AddHostedService<ReviewJobWorker>();
        services.AddHostedService<ReconciliationWorker>();
        services.AddHostedService<CleanupService>();
        return services;
    }
}
